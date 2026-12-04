using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using XDDocK.Agent;
using Xunit;

namespace XDDocK.Agent.Tests;

public class PhoneAppOfferTests
{
    /// <summary>A minimal binary AndroidManifest.xml: string pool, resource ids and the manifest element.</summary>
    internal static byte[] Manifest(string package, int versionCode, string versionName, bool utf8 = false)
    {
        string[] strings = ["versionCode", "versionName", "package", "manifest", versionName, package];
        var pool = new MemoryStream();
        var data = new MemoryStream();
        var offsets = new List<int>();
        foreach (var s in strings)
        {
            offsets.Add((int)data.Length);
            if (utf8)
            {
                var bytes = Encoding.UTF8.GetBytes(s);
                data.WriteByte((byte)s.Length); data.WriteByte((byte)bytes.Length); data.Write(bytes); data.WriteByte(0);
            }
            else
            {
                data.Write(BitConverter.GetBytes((ushort)s.Length)); data.Write(Encoding.Unicode.GetBytes(s)); data.Write(new byte[2]);
            }
        }
        while (data.Length % 4 != 0) data.WriteByte(0);
        var w = new BinaryWriter(pool);
        int header = 28, stringsStart = header + strings.Length * 4;
        w.Write((ushort)0x0001); w.Write((ushort)header); w.Write(stringsStart + (int)data.Length);
        w.Write(strings.Length); w.Write(0); w.Write(utf8 ? 0x100 : 0); w.Write(stringsStart); w.Write(0);
        foreach (var o in offsets) w.Write(o);
        w.Write(data.ToArray());

        var ids = new MemoryStream();
        w = new BinaryWriter(ids);
        w.Write((ushort)0x0180); w.Write((ushort)8); w.Write(16); w.Write(0x0101021b); w.Write(0x0101021c);

        var element = new MemoryStream();
        w = new BinaryWriter(element);
        w.Write((ushort)0x0102); w.Write((ushort)16); w.Write(16 + 20 + 3 * 20); w.Write(1); w.Write(-1);
        w.Write(-1); w.Write(3); w.Write((ushort)20); w.Write((ushort)20); w.Write((ushort)3); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        void Attr(int name, int raw, byte type, int value) { w.Write(-1); w.Write(name); w.Write(raw); w.Write((ushort)8); w.Write((byte)0); w.Write(type); w.Write(value); }
        Attr(0, -1, 0x10, versionCode);
        Attr(1, 4, 0x03, 4);
        Attr(2, 5, 0x03, 5);

        var xml = new MemoryStream();
        w = new BinaryWriter(xml);
        w.Write((ushort)0x0003); w.Write((ushort)8); w.Write(8 + (int)(pool.Length + ids.Length + element.Length));
        w.Write(pool.ToArray()); w.Write(ids.ToArray()); w.Write(element.ToArray());
        return xml.ToArray();
    }

    internal static void WriteApk(string path, string package, int versionCode, string versionName, string extra = "")
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var s = zip.CreateEntry("AndroidManifest.xml").Open()) s.Write(Manifest(package, versionCode, versionName));
        using (var s = zip.CreateEntry("classes.dex").Open()) s.Write(Encoding.UTF8.GetBytes("dex" + extra));
    }

    private static PhoneAppOffer NewOffer(string dir, PushStore? push = null) =>
        new(push ?? NewPush(dir), NullLogger<PhoneAppOffer>.Instance) { Dir = Path.Combine(dir, "updates"), Folders = [Path.Combine(dir, "exe")] };

    private static PushStore NewPush(string dir) => new(NullLogger<PushStore>.Instance, Path.Combine(dir, "events-" + Guid.NewGuid().ToString("N") + ".json"));

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "xddock-offer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "exe"));
        return dir;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsPackageAndVersionFromTheBinaryManifest(bool utf8)
    {
        var info = ApkInfo.Parse(Manifest("com.xddock.deskpanel", 63, "0.10.9", utf8));
        Assert.Equal(new ApkInfo("com.xddock.deskpanel", 63, "0.10.9"), info);
    }

    [Fact]
    public void RejectsWhatIsNotAManifest()
    {
        Assert.Null(ApkInfo.Parse([]));
        Assert.Null(ApkInfo.Parse(Encoding.UTF8.GetBytes("<manifest package='x'/>")));
        var cut = Manifest("com.xddock.deskpanel", 63, "0.10.9");
        Assert.Null(ApkInfo.Parse(cut.AsSpan(0, cut.Length - 30)));
    }

    [Fact]
    public void OffersTheNewestFileInTheProgramFolderAndIgnoresOtherApps()
    {
        var dir = TempDir();
        try
        {
            var offer = NewOffer(dir);
            Assert.Null(offer.Current());
            Assert.False(offer.Send());
            WriteApk(Path.Combine(dir, "exe", "XDDocK-0.10.8.apk"), "com.xddock.deskpanel", 62, "0.10.8");
            WriteApk(Path.Combine(dir, "exe", "XDDocK-0.10.9.apk"), "com.xddock.deskpanel", 63, "0.10.9");
            WriteApk(Path.Combine(dir, "exe", "XDDocK-9.9.9.apk"), "com.example.other", 999, "9.9.9");
            var current = offer.Current()!;
            Assert.Equal(("folder", 63L, "0.10.9"), (current.Source, current.VersionCode, current.VersionName));
            Assert.Equal(64, current.Sha256.Length);
            Assert.Equal(new FileInfo(current.Path).Length, current.Size);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task AChosenFileWinsAndCanBeRemoved()
    {
        var dir = TempDir();
        try
        {
            var offer = NewOffer(dir);
            WriteApk(Path.Combine(dir, "exe", "XDDocK-0.10.9.apk"), "com.xddock.deskpanel", 63, "0.10.9");
            var upload = Path.Combine(dir, "upload.apk");
            WriteApk(upload, "com.xddock.deskpanel", 61, "0.10.7");
            await using (var body = File.OpenRead(upload)) Assert.Equal("chosen", (await offer.ChooseAsync(body, default))!.Source);
            Assert.Equal(61, offer.Current()!.VersionCode);
            // a file that is not the XDDocK app is refused and the earlier choice stays
            var other = Path.Combine(dir, "other.apk");
            WriteApk(other, "com.example.other", 70, "1.0");
            await using (var body = File.OpenRead(other)) Assert.Null(await offer.ChooseAsync(body, default));
            await using (var body = new MemoryStream(Encoding.UTF8.GetBytes("not a zip"))) Assert.Null(await offer.ChooseAsync(body, default));
            Assert.Equal(61, offer.Current()!.VersionCode);
            Assert.Empty(Directory.GetFiles(Path.Combine(dir, "updates"), "*.tmp"));
            offer.RemoveChosen();
            Assert.Equal(("folder", 63L), (offer.Current()!.Source, offer.Current()!.VersionCode));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AReleaseIsOfferedOnlyWhenItIsNewerThanTheFolderFile()
    {
        var dir = TempDir();
        try
        {
            var offer = NewOffer(dir);
            var release = Path.Combine(dir, "release.apk");
            WriteApk(release, "com.xddock.deskpanel", 64, "0.11.0");
            offer.SetRelease(release);
            Assert.Equal("release", offer.Current()!.Source);
            WriteApk(Path.Combine(dir, "exe", "XDDocK-0.11.0.apk"), "com.xddock.deskpanel", 64, "0.11.0", "local build");
            Assert.Equal("folder", offer.Current()!.Source);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SendChangesTheTokenAndTellsThePanel()
    {
        var dir = TempDir();
        try
        {
            var push = NewPush(dir);
            var emitted = 0;
            push.Emitted += () => emitted++;
            var offer = NewOffer(dir, push);
            WriteApk(Path.Combine(dir, "exe", "XDDocK-0.10.9.apk"), "com.xddock.deskpanel", 63, "0.10.9");
            Assert.Equal(0, offer.SendToken);
            Assert.True(offer.Send());
            Assert.NotEqual(0, offer.SendToken);
            Assert.Equal(1, emitted);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void KeepsOnlyAWellFormedPhoneReport()
    {
        var offer = NewOffer(Path.Combine(Path.GetTempPath(), "xddock-offer-none"));
        offer.Report("zz", 1, "x");
        offer.Report(null, 1, "x");
        Assert.Null(offer.Phone);
        offer.Report(new string('A', 64), 63, "failed: \u0001signatures\ndiffer" + new string('x', 400));
        Assert.Equal(new string('a', 64), offer.Phone!.Sha256);
        Assert.Equal(160, offer.Phone.State.Length);
        Assert.StartsWith("failed: signaturesdiffer", offer.Phone.State);
    }
}

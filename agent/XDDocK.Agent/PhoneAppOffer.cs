using System.Security.Cryptography;

namespace XDDocK.Agent;

/// <summary>
/// The phone app file (APK) this computer offers to its phones, for updates without a cable: the phone asks
/// <c>/api/app/update</c> over its normal link (Wi-Fi or the USB tunnel), downloads <c>/api/app/apk</c>, checks the
/// SHA-256 and installs it with Android's package installer. Android itself refuses a file signed with another key.
/// The file is, in this order: the one chosen in Settings, the newest <c>XDDocK-*.apk</c> in the folder of the
/// program, or the APK of the latest GitHub release once the updater has downloaded and verified it.
/// </summary>
public sealed class PhoneAppOffer(PushStore push, ILogger<PhoneAppOffer> log)
{
    public const string Package = "com.xddock.deskpanel";
    public const long MaxApkBytes = 200L * 1024 * 1024;

    /// <summary>The file on offer. Source is "chosen", "folder" or "release".</summary>
    public sealed record Offer(string Path, string Source, string VersionName, long VersionCode, string Sha256, long Size);

    /// <summary>What a phone last said about itself when it asked for the offer.</summary>
    public sealed record PhoneReport(string Sha256, long VersionCode, string State, long At);

    internal string Dir { get; init; } = Path.Combine(AppPaths.LocalDir, "updates");
    /// <summary>Folders searched for XDDocK-*.apk: where the program is (a single-file exe unpacks elsewhere).</summary>
    internal string[] Folders { get; init; } =
        [.. new[] { Path.GetDirectoryName(Environment.ProcessPath), AppContext.BaseDirectory }
            .Where(f => !string.IsNullOrEmpty(f)).Select(f => f!).Distinct(StringComparer.OrdinalIgnoreCase)];

    private string ChosenPath => Path.Combine(Dir, "phone-app.apk");
    private readonly object _lock = new();
    private (string Path, long Size, DateTime Written, Offer? Offer) _cached;
    private string? _release;
    private long _send;

    /// <summary>Changes when Settings › Send to phone now is pressed; 0 until then. A phone installs once per value.</summary>
    public long SendToken => Interlocked.Read(ref _send);
    public PhoneReport? Phone { get; private set; }

    /// <summary>The APK of the latest release, downloaded and verified by <see cref="UpdateService"/>.</summary>
    public void SetRelease(string? path) { lock (_lock) _release = path; }

    public Offer? Current()
    {
        lock (_lock)
        {
            if (Describe(ChosenPath, "chosen") is { } chosen) return chosen;
            Offer? best = null;
            foreach (var folder in Folders)
            {
                string[] files;
                try { files = Directory.GetFiles(folder, "XDDocK-*.apk"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                foreach (var file in files)
                    if (Describe(file, "folder") is { } o && (best is null || o.VersionCode > best.VersionCode
                            || (o.VersionCode == best.VersionCode && File.GetLastWriteTimeUtc(o.Path) > File.GetLastWriteTimeUtc(best.Path))))
                        best = o;
            }
            if (_release is not null && Describe(_release, "release") is { } release && (best is null || release.VersionCode > best.VersionCode))
                best = release;
            return best;
        }
    }

    /// <summary>The offer for a file, or null when it is missing or not the XDDocK app. The hash is kept per file state.</summary>
    private Offer? Describe(string path, string source)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is 0 or > MaxApkBytes) return null;
            if (_cached.Path == path && _cached.Size == file.Length && _cached.Written == file.LastWriteTimeUtc)
                return _cached.Offer is null ? null : _cached.Offer with { Source = source };
            Offer? offer = null;
            if (ApkInfo.Read(path) is { Package: Package } info)
            {
                using var stream = file.OpenRead();
                offer = new Offer(path, source, info.VersionName, info.VersionCode, Convert.ToHexStringLower(SHA256.HashData(stream)), file.Length);
            }
            // one slot is enough for the chosen file; the folder scan re-reads a 3 MB file in a few milliseconds
            if (source == "chosen" || offer is not null) _cached = (path, file.Length, file.LastWriteTimeUtc, offer);
            return offer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("phone app file {Path}: {Msg}", path, ex.Message);
            return null;
        }
    }

    /// <summary>Stores an uploaded APK as the chosen file; null and nothing kept when it is not the XDDocK app.</summary>
    public async Task<Offer?> ChooseAsync(Stream body, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var temp = Path.Combine(Dir, $"phone-app-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = File.Create(temp))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    if ((total += read) > MaxApkBytes) return null;
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            if (ApkInfo.Read(temp) is not { Package: Package }) return null;
            lock (_lock)
            {
                File.Move(temp, ChosenPath, overwrite: true);
                _cached = default;
            }
            return Current();
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void RemoveChosen()
    {
        lock (_lock)
        {
            try { File.Delete(ChosenPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _cached = default;
        }
    }

    /// <summary>Tells the phones to install the offer now, also with automatic updates off. False when there is no file.</summary>
    public bool Send()
    {
        if (Current() is null) return false;
        Interlocked.Exchange(ref _send, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        push.Emit("appUpdate");
        return true;
    }

    /// <summary>Keeps what the phone said in its request for the offer (hash of its app, version code, state).</summary>
    public void Report(string? sha256, long versionCode, string? state)
    {
        if (sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit)) return;
        var text = new string((state ?? "").Where(c => c is >= ' ' and <= '~').Take(160).ToArray());
        Phone = new PhoneReport(sha256.ToLowerInvariant(), versionCode, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
}

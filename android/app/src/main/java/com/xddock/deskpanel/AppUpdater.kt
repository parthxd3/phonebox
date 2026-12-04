package com.xddock.deskpanel

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import android.util.Log
import org.json.JSONObject
import java.io.File
import java.net.URLEncoder
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Updates this app from the paired computer, without a cable: the computer offers an APK (Settings › Updates there),
 * the phone asks what is on offer over its normal link (Wi-Fi or the USB tunnel), downloads it, checks its SHA-256
 * against the offer and hands it to Android's package installer. Android refuses a file signed with another key and
 * a lower version by itself. From Android 12 an app may update itself without a prompt once the owner has allowed
 * it to install apps; older versions show Android's own install prompt.
 */
internal class AppUpdater(private val context: Context, private val link: AgentLink) {
    private val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
    private val worker = Executors.newSingleThreadExecutor()
    private val busy = AtomicBoolean()

    class Offer(val sha256: String, val versionCode: Long, val size: Long, val auto: Boolean, val send: Long)
    enum class Step { NOTHING, CURRENT, OLDER, WAIT, FAILED_BEFORE, INSTALL }

    /** Asks the computer and installs what it offers when that is due. [askPermission] runs when Android's permission is missing. */
    fun check(askPermission: () -> Unit) {
        if (!busy.compareAndSet(false, true)) return
        worker.execute {
            try { run(askPermission) }
            catch (e: Exception) { Log.w(TAG, "update check: ${e.message}") }
            finally { busy.set(false) }
        }
    }

    fun close() { worker.shutdownNow() }

    private fun run(askPermission: () -> Unit) {
        val own = ownApk() ?: return
        val state = URLEncoder.encode(prefs.getString(STATE, "") ?: "", "UTF-8")
        val reply = link.request("GET", "/api/app/update?have=${own.first}&code=${own.second}&state=$state")
        val text = reply.body.use { if (reply.code == 200) it.readBytes().toString(Charsets.UTF_8) else null } ?: return
        val json = JSONObject(text)
        if (!json.optBoolean("available")) return
        val offer = Offer(json.optString("sha256"), json.optLong("versionCode"), json.optLong("size"), json.optBoolean("auto"), json.optLong("send"))
        val asked = offer.send != 0L && offer.send != prefs.getLong(SEND, 0L)
        when (decide(own.first, own.second, offer, asked, prefs.getString(FAILED, "") ?: "")) {
            Step.NOTHING, Step.FAILED_BEFORE -> return
            Step.CURRENT -> { prefs.edit().putString(STATE, "current").remove(FAILED).remove(PENDING).apply(); return }
            Step.OLDER -> { note("older"); return }
            Step.WAIT -> { note("ready"); return }
            Step.INSTALL -> Unit
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) {
            note("permission")
            // asked once per file by itself, and every time the computer's "Send to phone now" is pressed
            if (asked || prefs.getString(PERMISSION_ASKED, "") != offer.sha256) {
                prefs.edit().putString(PERMISSION_ASKED, offer.sha256).apply()
                askPermission()
            }
            return // the send token is not stored: the next check, after the permission, still counts as asked
        }
        if (asked) prefs.edit().putLong(SEND, offer.send).apply()
        install(offer)
    }

    private fun note(state: String) = prefs.edit().putString(STATE, state).apply()

    private fun install(offer: Offer) {
        note("downloading")
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setAppPackageName(context.packageName)
        if (offer.size > 0) params.setSize(offer.size)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        val id = installer.createSession(params)
        val session = installer.openSession(id)
        try {
            val reply = link.request("GET", "/api/app/apk", DOWNLOAD_TIMEOUT_MS)
            val digest = MessageDigest.getInstance("SHA-256")
            var total = 0L
            reply.body.use { input ->
                if (reply.code != 200) throw IllegalStateException("the computer answered ${reply.code}")
                session.openWrite("base.apk", 0, if (offer.size > 0) offer.size else -1).use { out ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) {
                        val n = input.read(buffer)
                        if (n < 0) break
                        total += n
                        if (total > MAX_APK_BYTES || (offer.size > 0 && total > offer.size)) throw IllegalStateException("the file is larger than offered")
                        digest.update(buffer, 0, n)
                        out.write(buffer, 0, n)
                    }
                    session.fsync(out)
                }
            }
            if (hex(digest.digest()) != offer.sha256) throw IllegalStateException("the downloaded file does not match the offer")
            prefs.edit().putString(PENDING, offer.sha256).putString(STATE, "installing").apply()
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) PendingIntent.FLAG_MUTABLE else 0)
            val result = PendingIntent.getBroadcast(context, id, Intent(context, AppUpdateReceiver::class.java).setAction(ACTION_RESULT), flags)
            session.commit(result.intentSender)
        } catch (e: Exception) {
            runCatching { session.abandon() }
            // a download that broke is tried again at the next check; only Android's own refusal is remembered (AppUpdateReceiver)
            note("failed: ${e.message ?: e.javaClass.simpleName}")
            Log.w(TAG, "update download: ${e.message}")
        } finally {
            runCatching { session.close() }
        }
    }

    /** SHA-256 and version code of the installed APK; the hash is kept until the app is replaced. */
    private fun ownApk(): Pair<String, Long>? = try {
        val info = context.packageManager.getPackageInfo(context.packageName, 0)
        @Suppress("DEPRECATION")
        val code = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) info.longVersionCode else info.versionCode.toLong()
        val stamp = "${info.lastUpdateTime}/$code"
        var sha = if (prefs.getString(OWN_STAMP, "") == stamp) prefs.getString(OWN_SHA, null) else null
        if (sha == null) {
            val digest = MessageDigest.getInstance("SHA-256")
            File(context.applicationInfo.sourceDir).inputStream().use { input ->
                val buffer = ByteArray(64 * 1024)
                while (true) { val n = input.read(buffer); if (n < 0) break; digest.update(buffer, 0, n) }
            }
            sha = hex(digest.digest())
            prefs.edit().putString(OWN_STAMP, stamp).putString(OWN_SHA, sha).apply()
        }
        sha to code
    } catch (e: Exception) {
        Log.w(TAG, "own apk: ${e.message}")
        null
    }

    companion object {
        private const val TAG = "AppUpdater"
        const val PREFS = "app-update"
        const val STATE = "state"
        const val FAILED = "failed"
        const val PENDING = "pending"
        private const val SEND = "send"
        private const val PERMISSION_ASKED = "permission-asked"
        private const val OWN_STAMP = "own-stamp"
        private const val OWN_SHA = "own-sha"
        const val ACTION_RESULT = "com.xddock.deskpanel.APP_UPDATE_RESULT"
        private const val DOWNLOAD_TIMEOUT_MS = 120_000
        private const val MAX_APK_BYTES = 200L * 1024 * 1024

        fun hex(bytes: ByteArray): String = bytes.joinToString("") { "%02x".format(it) }

        /**
         * What to do with an offer. The same file is never installed again; a lower version never (Android would
         * refuse it); otherwise it installs when the computer has automatic updates on or "Send to phone now" was
         * pressed ([asked]). A file Android refused before is tried again only when asked.
         */
        fun decide(ownSha: String, ownCode: Long, offer: Offer, asked: Boolean, failedSha: String): Step = when {
            offer.sha256.length != 64 -> Step.NOTHING
            offer.sha256 == ownSha -> Step.CURRENT
            offer.versionCode < ownCode -> Step.OLDER
            !offer.auto && !asked -> Step.WAIT
            !asked && failedSha == offer.sha256 -> Step.FAILED_BEFORE
            else -> Step.INSTALL
        }
    }
}

/** Android's answer to an install started by [AppUpdater]: its own prompt to show, or why it refused. */
class AppUpdateReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val prefs = context.getSharedPreferences(AppUpdater.PREFS, Context.MODE_PRIVATE)
        when (intent.action) {
            AppUpdater.ACTION_RESULT -> when (val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
                PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                    prefs.edit().putString(AppUpdater.STATE, "approve").apply()
                    @Suppress("DEPRECATION")
                    val confirm = intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)
                    runCatching { context.startActivity(confirm!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
                        .onFailure { Log.w("AppUpdater", "install prompt: ${it.message}") }
                }
                PackageInstaller.STATUS_SUCCESS -> prefs.edit().putString(AppUpdater.STATE, "current").remove(AppUpdater.FAILED).apply()
                else -> {
                    val why = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: "status $status"
                    Log.w("AppUpdater", "install refused: $why")
                    // a prompt the owner dismissed is not a refusal of the file: the next "Send to phone now" asks again
                    val edit = prefs.edit().putString(AppUpdater.STATE, "failed: $why")
                    prefs.getString(AppUpdater.PENDING, null)?.let { edit.putString(AppUpdater.FAILED, it) }
                    edit.remove(AppUpdater.PENDING).apply()
                }
            }
            // The update replaced and stopped the app. Android 10 and newer only let an app on screen start an activity,
            // so the panel is reopened where that is allowed (older Android, or XDDocK as the home app) and a
            // notification offers it otherwise.
            Intent.ACTION_MY_PACKAGE_REPLACED -> {
                if (prefs.getString(AppUpdater.PENDING, null) == null) return // not an update this app started
                prefs.edit().remove(AppUpdater.PENDING).remove(AppUpdater.FAILED).putString(AppUpdater.STATE, "current").apply()
                val open = Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                runCatching { context.startActivity(open) }
                runCatching { notifyUpdated(context, open) }
            }
        }
    }

    private fun notifyUpdated(context: Context, open: Intent) {
        val manager = context.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        val builder = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            manager.createNotificationChannel(NotificationChannel(CHANNEL, context.getString(R.string.update_done), NotificationManager.IMPORTANCE_DEFAULT))
            Notification.Builder(context, CHANNEL)
        } else {
            @Suppress("DEPRECATION")
            Notification.Builder(context)
        }
        val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) PendingIntent.FLAG_IMMUTABLE else 0)
        manager.notify(NOTIFICATION, builder
            .setSmallIcon(R.drawable.ic_tile)
            .setContentTitle(context.getString(R.string.update_done))
            .setContentIntent(PendingIntent.getActivity(context, 0, open, flags))
            .setAutoCancel(true)
            .build())
    }

    private companion object {
        const val CHANNEL = "app-update"
        const val NOTIFICATION = 7301
    }
}

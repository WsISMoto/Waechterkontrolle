package de.waechterkontrolle.streife

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat

/** Zeigt die Vorwarnung zu einem festen Termin und geplante Durchsagen als Benachrichtigung (auch bei geschlossener App). */
class TerminReceiver : BroadcastReceiver() {
    companion object {
        const val DURCHSAGE = "de.waechterkontrolle.streife.DURCHSAGE"
    }

    override fun onReceive(context: Context, intent: Intent) {
        // nach einem Neustart des Handys sind alle Wecker weg: neu stellen und inzwischen Fälliges zeigen
        if (intent.action == DURCHSAGE || intent.action == Intent.ACTION_BOOT_COMPLETED) {
            App.init(context)
            App.durchsagenWecker()
            App.durchsagenZeigen()
            return
        }
        val text = intent.getStringExtra("text") ?: return
        val code = intent.getIntExtra("code", 1)
        val nm = context.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        if (Build.VERSION.SDK_INT >= 26) {
            nm.createNotificationChannel(
                NotificationChannel("termine", "Feste Kontrollzeiten", NotificationManager.IMPORTANCE_HIGH).apply {
                    enableVibration(true)
                }
            )
        }
        val open = PendingIntent.getActivity(
            context, 0, Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val n = NotificationCompat.Builder(context, "termine")
            .setSmallIcon(android.R.drawable.ic_dialog_info)
            .setContentTitle("Fester Termin")
            .setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setAutoCancel(true)
            .setContentIntent(open)
            .build()
        try {
            NotificationManagerCompat.from(context).notify(code, n)
        } catch (_: SecurityException) {
            // Benachrichtigungen vom Nutzer nicht erlaubt
        }
    }
}

/** Sofortige Benachrichtigung (z. B. neue Besonderheit, Tour geändert) – mit Vibration, öffnet die App. */
fun hinweisMelden(context: Context, titel: String, text: String) {
    val nm = context.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
    if (Build.VERSION.SDK_INT >= 26) {
        nm.createNotificationChannel(
            NotificationChannel("aenderungen", "Änderungen der Leitstelle", NotificationManager.IMPORTANCE_HIGH).apply {
                enableVibration(true)
            }
        )
    }
    val open = PendingIntent.getActivity(
        context, 1, Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )
    val n = NotificationCompat.Builder(context, "aenderungen")
        .setSmallIcon(android.R.drawable.ic_dialog_alert)
        .setContentTitle(titel)
        .setContentText(text)
        .setStyle(NotificationCompat.BigTextStyle().bigText(text))
        .setPriority(NotificationCompat.PRIORITY_HIGH)
        .setAutoCancel(true)
        .setContentIntent(open)
        .build()
    try {
        NotificationManagerCompat.from(context).notify((System.currentTimeMillis() % 100000).toInt() + 5000, n)
    } catch (_: SecurityException) {
        // Benachrichtigungen vom Nutzer nicht erlaubt
    }
}

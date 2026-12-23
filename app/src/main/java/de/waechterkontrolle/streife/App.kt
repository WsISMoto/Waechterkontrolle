package de.waechterkontrolle.streife

import android.annotation.SuppressLint
import android.content.Context
import android.content.SharedPreferences
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.net.Uri
import android.os.Bundle
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.exifinterface.media.ExifInterface
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okhttp3.Credentials
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import java.util.UUID
import javax.crypto.Mac
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import javax.crypto.spec.SecretKeySpec
import java.util.concurrent.TimeUnit
import kotlin.math.max

val DEFAULT_REVIERE = listOf("1", "2", "3", "4")

val DEFAULT_KATEGORIEN = listOf(
    "Fenster/Türen/Tore verschlossen" to false,
    "Tür/Tor/Fenster offen vorgefunden" to false,
    "Fenster/Tür/Tor defekt oder beschädigt" to true,
    "Vandalismus" to true,
    "Einbruch / Einbruchsversuch" to true,
    "Person angetroffen" to false,
    "Platzverweis erteilt" to false,  // ohne Namen (z. B. Schulhof) – keine Namenspflicht
    "Alarmfahrt" to false,
    "Scharfschaltung nicht möglich" to true,  // wichtig: geht sofort an die Leitstelle, Foto freiwillig
    "Sonstiges" to false,
)

const val PERSON_KATEGORIE = "Person angetroffen"

/** Kategorie, bei der der Name der angetroffenen Person Pflicht ist. */
fun istPersonKategorie(k: String): Boolean = k.trim().lowercase().startsWith("person")

/** "Person angetroffen" fehlt in älteren Einstellungen → vor "Sonstiges" ergänzen. */
fun mitPerson(l: List<Pair<String, Boolean>>): List<Pair<String, Boolean>> {
    if (l.any { istPersonKategorie(it.first) }) return l
    val i = l.indexOfFirst { it.first.equals("Sonstiges", true) }.let { if (it < 0) l.size else it }
    return l.subList(0, i) + (PERSON_KATEGORIE to false) + l.subList(i, l.size)
}

data class Kp(val id: String, val name: String, val standort: String, val tage: String = "") {
    /** Fällig heute? [tage] wie „Mo,Mi“ oder „Mo-Fr“ (auch über das Wochenende, „Fr-Mo“); leer = täglich. */
    fun heuteFaellig(): Boolean {
        if (tage.isBlank()) return true
        val namen = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
        val heute = App.einsatzTag().dayOfWeek.value - 1   // Tag der Schicht: nach Mitternacht zählt noch der Vortag
        return tage.split(',', ' ').filter { it.isNotBlank() }.any { tok ->
            val teile = tok.split('-').map { namen.indexOf(it.trim()) }
            when {
                teile.size == 1 -> teile[0] == heute
                teile.size == 2 && teile.all { it >= 0 } -> { val (a, b) = teile; if (a <= b) heute in a..b else heute >= a || heute <= b }
                else -> false
            }
        }.let { it || namen.none { n -> tage.contains(n) } }  // unlesbare Angabe: lieber prüfen als übersehen
    }
}
/** Fester Anfahrtszeitpunkt eines Objekts (HH:MM), optional nur an bestimmten Wochentagen (1 = Montag … 7 = Sonntag). */
data class Termin(val zeit: String, val tage: List<Int>)

/** Besetzt von–bis (z. B. Sitzwache 18:00–22:00), nur zur Anzeige. */
data class Fenster(val von: String, val bis: String, val tage: List<Int>) {
    fun text() = "$von–$bis Uhr"
    fun aktiv(now: LocalDateTime): Boolean {
        if (tage.isNotEmpty() && now.dayOfWeek.value !in tage) return false
        val t = now.hour * 60 + now.minute
        fun m(s: String) = s.substringBefore(":").toInt() * 60 + s.substringAfter(":").toInt()
        val a = m(von); val b = m(bis)
        return if (a <= b) t in a until b else (t >= a || t < b)
    }
}

/** Sommerzeit (EU): letzter Sonntag im März bis letzter Sonntag im Oktober – gleiche Regel wie im Windows-Programm. */
fun istSommerzeit(d: LocalDate): Boolean {
    fun letzterSonntag(m: Int): LocalDate {
        val e = LocalDate.of(d.year, m, 31)
        return e.minusDays(((e.dayOfWeek.value % 7)).toLong())
    }
    return !d.isBefore(letzterSonntag(3)) && d.isBefore(letzterSonntag(10))
}

/** Eintrag im Tagesplan eines Objekts (objekte.json → "plan").
 *  art: K = Kontrolle, zu = verschließen, auf = aufschließen, W = Wachkraft vor Ort.
 *  tage: 1 = Montag … 7 = Sonntag (leer = täglich); datum (JJJJ-MM-TT) = Sonderauftrag; saison: sommer/winter; monate 1..12. */
data class PlanEintrag(val nr: Int, val art: String, val anzahl: Int, val max: Int, val proWoche: Boolean, val tage: List<Int>,
                       val datum: String, val zeit: String, val bis: String, val saison: String, val monate: List<Int>, val text: String) {
    fun gilt(d: LocalDate): Boolean {
        if (datum.isNotEmpty()) { if (datum != d.toString()) return false }
        else if (tage.isNotEmpty() && d.dayOfWeek.value !in tage) return false
        if (saison == "sommer" && !istSommerzeit(d)) return false
        if (saison == "winter" && istSommerzeit(d)) return false
        if (monate.isNotEmpty() && d.monthValue !in monate) return false
        return true
    }
    /** Einfacher Eintrag (nur Uhrzeit und Wochentage) – solche Verschließ-Zeiten kann der Admin in der App ändern. */
    val einfach: Boolean get() = datum.isEmpty() && saison.isEmpty() && monate.isEmpty() && text.isEmpty() && bis.isEmpty()
    /** Morgens fällig (Aufschließen oder Uhrzeit vor 12 Uhr)? Dann zählt bei Nachtschichten der Kalendertag des Morgens. */
    val morgens: Boolean get() = if (zeit.isNotEmpty()) zeit < "12:00" else art == "auf"
    val titel: String get() = when (art) {
        "zu" -> "🔒 Verschließen"; "auf" -> "🔓 Aufschließen"; "W" -> "👤 Wachkraft vor Ort"; else -> "👁 Kontrolle"
    } + (if (zeit.isNotEmpty()) " $zeit" + (if (bis.isNotEmpty()) "–$bis" else "") + " Uhr" else "") +
        (if (datum.isNotEmpty()) " (Sonderauftrag)" else "") + (if (text.isNotEmpty()) " – $text" else "")
}

data class Objekt(val id: String, val name: String, val adresse: String, val kps: List<Kp>, val termine: List<Termin> = emptyList(), val hinweis: String = "",
                  val fenster: List<Fenster> = emptyList(), val plan: List<PlanEintrag> = emptyList(),
                  val hausverbote: Boolean = false,
                  /** Objekt-Info / Kurzanleitung (z. B. PIN der Alarmanlage, Bedienung) – nur auf Knopfdruck angezeigt. */
                  val info: String = "",
                  /** Höchstdauer eines Rundgangs in Minuten (0 = keine Grenze). */
                  val maxMinuten: Int = 0)

/** Hausverbot für ein Objekt (Nextcloud: Hausverbote/<id>.json, Fotos <id>_<n>.jpg). bis = JJJJ-MM-TT, gilt einschließlich.
 *  Nach Ablauf löschen App und Leitstelle Eintrag und Fotos automatisch. offen = noch nicht gesendet. */
data class Hausverbot(val id: String, val objekt: String, val objektName: String, val name: String, val beschreibung: String,
                      val grund: String, val bis: String, val erstellt: String, val von: String, val fotos: List<String>,
                      val offen: Boolean = false) {
    fun bisDatum(): LocalDate? = runCatching { LocalDate.parse(bis.take(10)) }.getOrNull()
    fun abgelaufen(heute: LocalDate = LocalDate.now()): Boolean = bisDatum()?.isBefore(heute) ?: false
    fun bisText(): String = bisDatum()?.format(DateTimeFormatter.ofPattern("dd.MM.yyyy")) ?: bis
    fun json(): JSONObject = JSONObject().put("id", id).put("objekt", objekt).put("objektName", objektName).put("name", name)
        .put("beschreibung", beschreibung).put("grund", grund).put("bis", bis).put("erstellt", erstellt).put("von", von)
        .put("fotos", JSONArray(fotos))

    companion object {
        fun aus(j: JSONObject, offen: Boolean = false) = Hausverbot(
            j.optString("id"), j.optString("objekt"), j.optString("objektName"), j.optString("name"), j.optString("beschreibung"),
            j.optString("grund"), j.optString("bis"), j.optString("erstellt"), j.optString("von"),
            strList(j.optJSONArray("fotos")).filter { '/' !in it && '\\' !in it }, offen,
        )

        /** "HV2026…_2.jpg" -> "HV2026…" */
        fun fotoId(n: String) = n.substringBeforeLast('_')
    }
}

/** Besonderheit an einem Objekt (z. B. „Fremdfirma vor Ort“) – Nextcloud: Besonderheiten/<id>.json.
 *  ab/bis = JJJJ-MM-TT (einschließlich, ab leer = sofort). quelle "App" = von der Streife, die Leitstelle prüft sie
 *  (geprueft = „Zeit Name“). Nach Ablauf blenden App und Leitstelle sie aus; die Leitstelle löscht sie später. */
data class Besonderheit(val id: String, val objekt: String, val objektName: String, val text: String, val ab: String,
                        val bis: String, val erstellt: String, val wer: String, val quelle: String, val geprueft: String = "",
                        val offen: Boolean = false,
                        /** Objektzeiten nur für diesen Tag, von der Wachkraft geändert (z. B. "18:00–23:00, 06:00–08:00"). */
                        val zeiten: String = "") {
    private fun datum(s: String): LocalDate? = runCatching { LocalDate.parse(s.take(10)) }.getOrNull()
    fun gilt(heute: LocalDate = LocalDate.now()): Boolean =
        (datum(ab)?.isAfter(heute) != true) && (datum(bis)?.isBefore(heute) != true)
    fun bisText(): String = datum(bis)?.format(DateTimeFormatter.ofPattern("dd.MM.")) ?: bis
    fun json(): JSONObject = JSONObject().put("id", id).put("objekt", objekt).put("objektName", objektName).put("text", text)
        .put("ab", ab).put("bis", bis).put("erstellt", erstellt).put("wer", wer).put("quelle", quelle).put("geprueft", geprueft)
        .apply { if (zeiten.isNotBlank()) put("zeiten", zeiten) }

    companion object {
        fun aus(j: JSONObject, offen: Boolean = false) = Besonderheit(j.optString("id"), j.optString("objekt"),
            j.optString("objektName"), j.optString("text"), j.optString("ab"), j.optString("bis"), j.optString("erstellt"),
            j.optString("wer"), j.optString("quelle"), j.optString("geprueft"), offen, j.optString("zeiten"))
    }
}

/** Fälliger fester Termin für die Anzeige: state 0 = gleich, 1 = jetzt (Karenz), 2 = überfällig. */
data class Anstehend(val key: String, val oid: String, val zeit: String, val minuten: Long, val state: Int)
/** Änderung durch den App-Administrator (liegt als Datei in Nextcloud/Aenderungen). typ: entfernen | hinzufuegen | verschieben | zuweisen | tour_neu (Name, Revier, Objekte kommagetrennt in oid) */
data class Befehl(val id: String, val zeit: Long, val typ: String, val tourId: String, val oid: String = "",
                  val nach: String = "", val fahrer: String = "", val von: String = "", val name: String = "", val revier: String = "")

/** Live-Stand eines Fahrers für den Administrator (Datei Status/<start>_<einsatz>.json). */
data class FahrerStatus(val einsatz: String, val fahrer: String, val beifahrer: String, val tour: String, val revier: String,
                        val fahrzeug: String, val start: Long, val zeit: Long, val ende: Boolean, val objekte: List<String>,
                        val besuche: Map<String, Int>, val nicht: Set<String>, val aktiv: String)

const val BEFEHL_GUELTIG_MS = 20 * 3600_000L

/** Entfernt das letzte noch nicht abgearbeitete Vorkommen der ID. Gibt den entfernten Index zurück (-1 = nichts). */
fun removeLast(ids: MutableList<String>, oid: String, done: Int): Int {
    if (ids.count { it == oid } <= done) return -1
    val i = ids.lastIndexOf(oid)
    ids.removeAt(i)
    return i
}

/** verschluss/aufschluss: Indizes der Stopps, an denen DIESE Tour verschließt (🔒) bzw. aufschließt (🔓). */
data class Tour(val id: String, val name: String, val revier: String, val objekte: List<String>, val verschluss: Set<Int> = emptySet(),
                val aufschluss: Set<Int> = emptySet(), val art: String = "Nacht", val tage: Set<String> = emptySet(),
                val wochentage: Set<String> = emptySet(), val dienst: String = "", val admin: Boolean = false,
                /** Kürzel der Fahrer (von der Leitstelle eingeteilt). */
                val fahrer: List<String> = emptyList(),
                /** Info der Leitstelle je Stopp: "ID#n" (n-ter Besuch des Objekts) → Text. */
                val infos: Map<String, String> = emptyMap()) {
    /** Tagestour (von der Leitstelle für bestimmte Tage freigegeben). */
    val tagestour get() = tage.isNotEmpty()

    /** Wochentour (fester Wochenplan): fährt jede Woche an festen Wochentagen ("Mo" … "So"). */
    val wochentour get() = !tagestour && wochentage.isNotEmpty()

    /** Gilt die Tages-/Wochentour jetzt? Nacht-, Verschluss- und Spätdienste laufen bis 12 Uhr des Folgetags. */
    fun giltJetzt(jetzt: LocalDateTime = LocalDateTime.now()): Boolean {
        val tag = if (art.startsWith("Nacht") && jetzt.hour < 12) jetzt.toLocalDate().minusDays(1) else jetzt.toLocalDate()
        if (tagestour) return tag.toString() in tage
        return wochentour && WOCHENTAGE[tag.dayOfWeek.value - 1] in wochentage
    }

    companion object {
        val WOCHENTAGE = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
    }
}

/** "infos" einer Tour ([{stopp, id, text}]) → "ID#n" → Text. Passt die ID nicht zum Stopp, wird die Info weggelassen. */
fun parseInfos(a: JSONArray?, ids: List<String>): Map<String, String> =
    if (a == null) emptyMap() else (0 until a.length()).mapNotNull { n ->
        val e = a.optJSONObject(n) ?: return@mapNotNull null
        val i = e.optInt("stopp", -1)
        val oid = ids.getOrNull(i)
        val text = e.optString("text").trim()
        if (oid == null || oid != e.optString("id") || text.isEmpty()) null
        else "$oid#${ids.subList(0, i + 1).count { it == oid }}" to text
    }.toMap()

data class Session(
    val einsatz: String,
    val revier: String,
    val tourId: String,
    val tourName: String,
    val fahrer: String,
    val beifahrer: String,
    val funk: String,
    val bodycam: String,
    val fahrzeug: String,
    val objekte: List<String>,
    val visited: Set<String> = emptySet(),
    val namen: Map<String, String> = emptyMap(),
    val besuche: Map<String, Int> = emptyMap(),
    val letzterBesuch: Map<String, Long> = emptyMap(),
    val erledigt: Set<String> = emptySet(),
    val verpasst: Set<String> = emptySet(),
    val start: Long = 0,
    val aktiverBesuch: String = "",
    val bfunk: String = "",
    val bbodycam: String = "",
    val verschluss: Set<String> = emptySet(),
    val nicht: Set<String> = emptySet(),
    val cmds: Set<String> = emptySet(),
    /** Erledigte Aufträge ("ID|zu", "ID|auf"): verschlossen / aufgeschlossen. */
    val auftraege: Set<String> = emptySet(),
    /** Stopps, an denen diese Tour heute aufschließt ("ID#n"), analog zu verschluss. */
    val aufschluss: Set<String> = emptySet(),
    /** Objekte, die diese Tour verschließen würde (🔒 in der Tour, unabhängig vom Tag) – für „heute NICHT verschließen“. */
    val markiertZu: Set<String> = emptySet(),
    /** Was je Besuch eingetragen wurde: "ID#n\tHH:mm\tText" – für die Ansicht abgeschlossener Kontrollen. */
    val protokoll: List<String> = emptyList(),
    /** Objekte der Tour laut touren.json beim letzten Abgleich (ohne Admin-Befehle) – um spätere Änderungen
     *  (z. B. in der Leitstelle neu hinzugefügte Objekte) in die laufende Kontrolle zu übernehmen. null = noch unbekannt. */
    val tourStand: List<String>? = null,
) {
    fun toJson(): String = JSONObject()
        .put("einsatz", einsatz).put("revier", revier).put("tourId", tourId).put("tourName", tourName)
        .put("fahrer", fahrer).put("beifahrer", beifahrer).put("funk", funk).put("bodycam", bodycam)
        .put("fahrzeug", fahrzeug).put("objekte", JSONArray(objekte)).put("visited", JSONArray(visited.toList()))
        .put("namen", JSONObject(namen)).put("besuche", JSONObject(besuche)).put("letzterBesuch", JSONObject(letzterBesuch))
        .put("erledigt", JSONArray(erledigt.toList())).put("verpasst", JSONArray(verpasst.toList())).put("start", start).put("aktiverBesuch", aktiverBesuch).put("bfunk", bfunk).put("bbodycam", bbodycam).put("verschluss", JSONArray(verschluss.toList())).put("nicht", JSONArray(nicht.toList())).put("cmds", JSONArray(cmds.toList()))
        .put("auftraege", JSONArray(auftraege.toList()))
        .put("aufschluss", JSONArray(aufschluss.toList())).put("markiertZu", JSONArray(markiertZu.toList()))
        .put("protokoll", JSONArray(protokoll))
        .apply { tourStand?.let { put("tourStand", JSONArray(it)) } }
        .toString()

    companion object {
        fun fromJson(s: String): Session {
            val j = JSONObject(s)
            return Session(
                j.getString("einsatz"), j.optString("revier"), j.optString("tourId"), j.optString("tourName"),
                j.optString("fahrer"), j.optString("beifahrer"), j.optString("funk"), j.optString("bodycam"),
                j.optString("fahrzeug"), strList(j.optJSONArray("objekte")), strList(j.optJSONArray("visited")).toSet(),
                j.optJSONObject("namen")?.let { n -> n.keys().asSequence().associateWith { k -> n.getString(k) } } ?: emptyMap(),
                j.optJSONObject("besuche")?.let { n -> n.keys().asSequence().associateWith { k -> n.getInt(k) } } ?: emptyMap(),
                j.optJSONObject("letzterBesuch")?.let { n -> n.keys().asSequence().associateWith { k -> n.getLong(k) } } ?: emptyMap(),
                strList(j.optJSONArray("erledigt")).toSet(), strList(j.optJSONArray("verpasst")).toSet(), j.optLong("start", 0),
                j.optString("aktiverBesuch"), j.optString("bfunk"), j.optString("bbodycam"),
                strList(j.optJSONArray("verschluss")).toSet(),
                strList(j.optJSONArray("nicht")).toSet(),
                strList(j.optJSONArray("cmds")).toSet(),
                strList(j.optJSONArray("auftraege")).toSet(),
                strList(j.optJSONArray("aufschluss")).toSet(),
                strList(j.optJSONArray("markiertZu")).toSet(),
                strList(j.optJSONArray("protokoll")),
                j.optJSONArray("tourStand")?.let { strList(it) },
            )
        }
    }
}

fun strList(a: JSONArray?): List<String> =
    if (a == null) emptyList() else (0 until a.length()).map { a.getString(it) }

/** Minimaler WebDAV-Client für Nextcloud. */
fun normalizeUrl(url: String): String {
    var u = url.trim()
    if (u.isNotEmpty() && !u.contains("://")) u = "https://$u"
    u = u.split(Regex("/(remote\\.php|index\\.php|apps/|login)"), limit = 2)[0]
    return u.trimEnd('/')
}

/** WebDAV-Zugriff auf einen Nextcloud-Ordner. Mit [merker] (z. B. "config.json") wird beim ersten Zugriff gesucht,
 *  wo der Ordner wirklich liegt: wie eingestellt, direkt im Konto oder unter
 *  „Shared/“. So finden die Handys ihn auch nach dem Verschieben; [gefunden] merkt sich den neuen Ort. */
class Dav(base0: String, private val user: String, pass: String, gewuenscht0: String,
          private val merker: String? = null, private val gefunden: ((String) -> Unit)? = null) {
    private val base = normalizeUrl(base0)
    private val client = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS).readTimeout(40, TimeUnit.SECONDS).writeTimeout(60, TimeUnit.SECONDS)
        .build()
    private val auth = Credentials.basic(user, pass)
    private val root = base.trimEnd('/') + "/remote.php/dav/files/" + Uri.encode(user) + "/"
    private val dirs = mutableSetOf<String>()
    private val gewuenscht = gewuenscht0.trim('/')
    private var folder = gewuenscht
    private var aufgeloest = merker == null

    companion object {
        private val cache = mutableMapOf<String, Pair<String, Long>>()

        fun kandidaten(f0: String): List<String> {
            val f = f0.trim('/')
            val name = f.substringAfterLast('/')
            return listOf(f, name, "Shared/$name")
                .filter { it.isNotEmpty() }.distinct()
        }
    }

    private fun existiert(pfad: String): Boolean {
        val u = root + pfad.split("/").filter { it.isNotEmpty() }.joinToString("/") { Uri.encode(it) }
        val xml = """<?xml version="1.0"?><d:propfind xmlns:d="DAV:"><d:prop><d:getetag/></d:prop></d:propfind>"""
        val req = Request.Builder().url(u).header("Authorization", auth).header("Depth", "0")
            .method("PROPFIND", xml.toRequestBody("application/xml".toMediaType())).build()
        client.newCall(req).execute().use {
            if (it.code == 404) return false
            if (!it.isSuccessful) throw IOException("PROPFIND ${it.code}")
            return true
        }
    }

    /** Aktueller Ordner (beim ersten Aufruf bzw. mit neu = true gesucht; Ergebnis 2 Minuten für alle Dav-Objekte gemerkt). */
    @Synchronized
    private fun ordner(neu: Boolean = false): String {
        if (aufgeloest && !neu) return folder
        aufgeloest = true
        val m = merker ?: return folder
        val key = "$root|$gewuenscht"
        val hit = synchronized(cache) { cache[key] }
        if (!neu && hit != null && System.currentTimeMillis() - hit.second < 120_000L) {
            folder = hit.first
            return folder
        }
        val treffer = try {
            kandidaten(gewuenscht).firstOrNull { existiert("$it/$m") }
        } catch (e: IOException) {
            return folder  // offline: eingestellter Ordner, der eigentliche Zugriff meldet den Fehler
        }
        folder = treffer ?: gewuenscht
        synchronized(cache) { cache[key] = folder to System.currentTimeMillis() }
        if (treffer != null && treffer != gewuenscht) gefunden?.invoke(treffer)
        return folder
    }

    private fun parts(rel: String) = "${ordner()}/$rel".split("/").filter { it.isNotEmpty() }
    private fun url(rel: String) = root + parts(rel).joinToString("/") { Uri.encode(it) }

    private fun mkdirs(rel: String, nochmal: Boolean = true) {
        val basis = ordner().split("/").count { it.isNotEmpty() }
        val cur = mutableListOf<String>()
        for ((i, p) in parts(rel).withIndex()) {
            cur.add(p)
            val key = cur.joinToString("/")
            if (key in dirs) continue
            val u = root + cur.joinToString("/") { Uri.encode(it) }
            val req = Request.Builder().url(u).header("Authorization", auth).method("MKCOL", null).build()
            var angelegt = false
            client.newCall(req).execute().use {
                if (!it.isSuccessful && it.code != 405) throw IOException("MKCOL ${it.code}")
                angelegt = it.code == 201
            }
            if (angelegt && i < basis && merker != null && nochmal) {
                // Der Programm-Ordner selbst fehlte – wurde er gerade verschoben?
                // Dann den eben angelegten leeren Ordner wieder entfernen und am neuen Ort schreiben.
                val alt = folder
                if (ordner(neu = true) != alt) {
                    client.newCall(Request.Builder().url(u).header("Authorization", auth).delete().build()).execute().close()
                    dirs.clear()
                    return mkdirs(rel, false)
                }
            }
            dirs.add(key)
        }
    }

    fun put(rel: String, data: ByteArray, mime: String) {
        mkdirs(rel.substringBeforeLast('/', ""))
        val req = Request.Builder().url(url(rel)).header("Authorization", auth)
            .put(data.toRequestBody(mime.toMediaType())).build()
        client.newCall(req).execute().use { if (!it.isSuccessful) throw IOException("PUT ${it.code}") }
    }

    /** Nextcloud-Datei-ID (für Kommentare/Benachrichtigungen). */
    fun fileId(rel: String): String? {
        val xml = """<?xml version="1.0"?><d:propfind xmlns:d="DAV:" xmlns:oc="http://owncloud.org/ns"><d:prop><oc:fileid/></d:prop></d:propfind>"""
        val req = Request.Builder().url(url(rel)).header("Authorization", auth).header("Depth", "0")
            .method("PROPFIND", xml.toRequestBody("application/xml".toMediaType())).build()
        client.newCall(req).execute().use {
            if (!it.isSuccessful) return null
            return Regex("<oc:fileid>(\\d+)</oc:fileid>").find(it.body?.string() ?: "")?.groupValues?.get(1)
        }
    }

    /** Kommentar mit @Erwähnung an einer Datei: löst bei den erwähnten Nutzern eine Nextcloud-Benachrichtigung aus. */
    fun comment(fileId: String, message: String) {
        val body = JSONObject().put("actorType", "users").put("verb", "comment").put("message", message).toString()
        val req = Request.Builder().url(base.trimEnd('/') + "/remote.php/dav/comments/files/" + fileId)
            .header("Authorization", auth).post(body.toRequestBody("application/json".toMediaType())).build()
        client.newCall(req).execute().use { if (!it.isSuccessful) throw IOException("COMMENT ${it.code}") }
    }

    /** Datei löschen (fehlt sie schon, ist das auch in Ordnung). */
    fun delete(rel: String) {
        val req = Request.Builder().url(url(rel)).header("Authorization", auth).delete().build()
        client.newCall(req).execute().use { if (!it.isSuccessful && it.code != 404) throw IOException("DELETE ${it.code}") }
    }

    /** Dateinamen (ohne Pfad) in einem Unterordner; leer, wenn er nicht existiert. */
    fun listNames(rel: String): List<String> = listAlle(rel).filter { n -> n.endsWith(".json") }

    /** Alle Namen (JSON, Fotos …) in einem Unterordner; leer, wenn er nicht existiert. */
    fun listAlle(rel: String): List<String> {
        val xml = """<?xml version="1.0"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/></d:prop></d:propfind>"""
        val req = Request.Builder().url(url(rel).trimEnd('/') + "/").header("Authorization", auth).header("Depth", "1")
            .method("PROPFIND", xml.toRequestBody("application/xml".toMediaType())).build()
        client.newCall(req).execute().use {
            if (it.code == 404) return emptyList()
            if (!it.isSuccessful) throw IOException("PROPFIND ${it.code}")
            return Regex("<d:href>([^<]+)</d:href>", RegexOption.IGNORE_CASE).findAll(it.body?.string() ?: "")
                .map { m -> Uri.decode(m.groupValues[1].trimEnd('/').substringAfterLast('/')) }
                .filter { n -> n.isNotEmpty() && n != rel.trimEnd('/').substringAfterLast('/') }.toList()
        }
    }

    /** Inhalt + ETag (null/null, wenn die Datei fehlt) – für Änderungen ohne fremde Änderungen zu überschreiben. */
    fun getMitEtag(rel: String): Pair<ByteArray?, String?> {
        val req = Request.Builder().url(url(rel)).header("Authorization", auth).get().build()
        client.newCall(req).execute().use {
            if (it.code == 404) return null to null
            if (!it.isSuccessful) throw IOException("GET ${it.code}")
            return it.body?.bytes() to it.header("ETag")
        }
    }

    /** Schreiben nur, wenn die Datei seit dem Lesen unverändert ist (If-Match). false = inzwischen geändert (neu lesen). */
    fun putWennUnveraendert(rel: String, data: ByteArray, etag: String): Boolean {
        val req = Request.Builder().url(url(rel)).header("Authorization", auth).header("If-Match", etag)
            .put(data.toRequestBody("application/json".toMediaType())).build()
        client.newCall(req).execute().use {
            if (it.code == 412) return false
            if (!it.isSuccessful) throw IOException("PUT ${it.code}")
            return true
        }
    }

    /** Liefert null, wenn die Datei nicht existiert. */
    fun get(rel: String): ByteArray? {
        val req = Request.Builder().url(url(rel)).header("Authorization", auth).get().build()
        client.newCall(req).execute().use {
            if (it.code == 404) return null
            if (!it.isSuccessful) throw IOException("GET ${it.code}")
            return it.body?.bytes()
        }
    }
}

/** GPS-Position (letzter bekannter Wert, während der Kontrolle laufend aktualisiert). */
object Loc : LocationListener {
    @Volatile
    var last: Location? = null
    private var started = false

    @SuppressLint("MissingPermission")
    fun start(ctx: Context) {
        if (started) return
        if (ContextCompat.checkSelfPermission(ctx, android.Manifest.permission.ACCESS_FINE_LOCATION)
            != PackageManager.PERMISSION_GRANTED
        ) return
        val lm = ctx.getSystemService(Context.LOCATION_SERVICE) as LocationManager
        started = true
        for (p in lm.getProviders(true)) {
            try {
                lm.getLastKnownLocation(p)?.let { l -> if (last == null || l.time > last!!.time) last = l }
                lm.requestLocationUpdates(p, 15000L, 0f, this, Looper.getMainLooper())
            } catch (_: Exception) {
            }
        }
    }

    override fun onLocationChanged(location: Location) {
        last = location
    }

    @Deprecated("Deprecated in Java")
    override fun onStatusChanged(provider: String?, status: Int, extras: Bundle?) {
    }

    override fun onProviderEnabled(provider: String) {}
    override fun onProviderDisabled(provider: String) {}
}

object App {
    private lateinit var ctx: Context
    private lateinit var prefs: SharedPreferences
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val mutex = Mutex()

    var pending by mutableIntStateOf(0)
    var status by mutableStateOf("")
    var fahrzeuge by mutableStateOf<List<String>>(emptyList())
    var mitarbeiter by mutableStateOf<List<String>>(emptyList())
    var funkgeraete by mutableStateOf((1..10).map { it.toString() })
    var bodycams by mutableStateOf((1..8).map { it.toString() })
    var kategorien by mutableStateOf<List<Pair<String, Boolean>>>(DEFAULT_KATEGORIEN)
    /** Arten, bei denen ein Foto erlaubt ist (sonst kein Foto-Knopf). */
    var fotoArten by mutableStateOf<Set<String>>(DEFAULT_KATEGORIEN.filter { it.second }.map { it.first }.toSet())
    /** Textbausteine der Leitstelle für die Vorschläge beim Tippen. */
    var textVorschlaege by mutableStateOf<List<String>>(emptyList())

    fun fotoErlaubt(kategorie: String) = kategorie.isNotBlank() && kategorie in fotoArten

    /** Frühere Texte dieses Handys (neueste zuerst, höchstens 200) – Quelle für die Vorschläge. */
    fun textVerlauf(): List<String> = runCatching { strList(JSONArray(prefs.getString("textverlauf", "[]"))) }.getOrDefault(emptyList())

    fun merkeText(t: String) {
        val s = t.trim()
        if (s.length < 4) return
        val l = (listOf(s) + textVerlauf().filter { !it.equals(s, true) }).take(200)
        prefs.edit().putString("textverlauf", JSONArray(l).toString()).apply()
    }

    /** Vorschläge wie in Excel: erst Texte, die so anfangen, dann solche, die das Getippte enthalten. */
    fun vorschlaege(eingabe: String, max: Int = 4): List<String> {
        val e = eingabe.trim()
        if (e.length < 2) return emptyList()
        val alle = (textVerlauf() + textVorschlaege).distinctBy { it.lowercase() }.filter { !it.equals(e, true) }
        return (alle.filter { it.startsWith(e, true) } + alle.filter { !it.startsWith(e, true) && it.contains(e, true) })
            .distinct().take(max)
    }
    var benachrichtigen by mutableStateOf<List<String>>(emptyList())
    var wichtigSofort by mutableStateOf(false)
    var reviere by mutableStateOf(DEFAULT_REVIERE)
    var qrKey by mutableStateOf("")
    var settingsHash by mutableStateOf("")
    var vorwarnungMin by mutableIntStateOf(30)
    var karenzMin by mutableIntStateOf(10)
    var objekte by mutableStateOf<Map<String, Objekt>>(emptyMap())
    var touren by mutableStateOf<List<Tour>>(emptyList())

    /** Touren, die jetzt gefahren werden: die heute freigegebenen Tagestouren (ohne Tagesfreigabe wie bisher alle). */
    var nurFreigegeben = false   // config.json „tagestouren“: die Leitstelle gibt Touren je Tag frei

    fun tourenJetzt(): List<Tour> {
        if (!nurFreigegeben && !tagesplanung) return touren
        return touren.filter { it.admin || ((it.tagestour || it.wochentour) && it.giltJetzt()) }
    }

    /** Wer soll die Tour fahren? Eine Zuweisung durch den Administrator geht der Einteilung der Leitstelle vor. */
    fun fahrerVon(t: Tour): List<String> = zuweisungen[t.id]?.takeIf { it.isNotBlank() }?.let { listOf(it) } ?: t.fahrer

    /** Touren werden je Tag geplant (Tagestouren freigegeben oder fester Wochenplan). */
    val tagesplanung get() = touren.any { it.tagestour || it.wochentour }
    var session by mutableStateOf<Session?>(null)
    var adminHash by mutableStateOf("")
    var fahrerStatus by mutableStateOf<List<FahrerStatus>>(emptyList())
    var befehle by mutableStateOf<List<Befehl>>(emptyList())
    var zuweisungen by mutableStateOf<Map<String, String>>(emptyMap())
    private var baseTouren: List<Tour> = emptyList()

    var url: String
        get() = prefs.getString("url", "") ?: ""
        set(v) = prefs.edit().putString("url", normalizeUrl(v)).apply()
    var user: String
        get() = prefs.getString("user", "") ?: ""
        set(v) = prefs.edit().putString("user", v.trim()).apply()
    var pass: String
        get() = prefs.getString("pass", "") ?: ""
        set(v) = prefs.edit().putString("pass", v.trim()).apply()
    var folder: String
        get() = prefs.getString("folder", "Waechterkontrolle") ?: "Waechterkontrolle"
        set(v) = prefs.edit().putString("folder", v.trim().ifEmpty { "Waechterkontrolle" }).apply()
    var revier: String
        get() = prefs.getString("revier_s", "1") ?: "1"
        set(v) = prefs.edit().putString("revier_s", v).apply()

    fun lastVal(k: String) = prefs.getString("last_$k", "") ?: ""
    fun saveLast(k: String, v: String) = prefs.edit().putString("last_$k", v).apply()

    /** Dieses Handy ist als Administrator-Gerät freigeschaltet (gilt nur, solange das Admin-Passwort unverändert ist). */
    val adminAktiv: Boolean
        get() = adminHash.isNotBlank() && prefs.getString("admin_hash", "") == adminHash

    /** Prüft das Admin-Passwort; nach 5 Fehlversuchen 15 Minuten Sperre. Gibt eine Fehlermeldung oder null zurück. */
    fun adminLogin(pw: String): String? {
        if (adminHash.isBlank()) return "Es ist noch kein Admin-Passwort festgelegt (Windows-Programm, Einstellungen)."
        val now = System.currentTimeMillis()
        val lock = prefs.getLong("admin_lock", 0L)
        if (now < lock) return "Gesperrt – bitte in ${(lock - now) / 60000 + 1} Min erneut versuchen."
        if (sha256Hex(pw) == adminHash) {
            prefs.edit().putString("admin_hash", adminHash).putInt("admin_fail", 0).apply()
            return null
        }
        val fails = prefs.getInt("admin_fail", 0) + 1
        prefs.edit().putInt("admin_fail", if (fails >= 5) 0 else fails)
            .putLong("admin_lock", if (fails >= 5) now + 15 * 60_000L else 0L).apply()
        return "Falsches Passwort"
    }

    fun adminAbmelden() { prefs.edit().remove("admin_hash").apply() }

    fun init(c: Context) {
        if (this::ctx.isInitialized) return
        ctx = c.applicationContext
        prefs = ctx.getSharedPreferences("cfg", Context.MODE_PRIVATE)
        loadCache()
        prefs.getString("session", null)?.let { s -> runCatching { session = Session.fromJson(s) } }
        pending = countPending()
    }

    private fun dav(): Dav? =
        if (url.isBlank() || user.isBlank() || pass.isBlank()) null
        else Dav(url, user, pass, folder, merker = "config.json") { neu -> folder = neu }  // verschobenen Ordner merken

    // ------------------------------------------------------------------ Daten von der Leitstelle
    private fun cacheFile(n: String) = File(ctx.filesDir, "cache_$n.json")

    private fun loadCache() {
        cacheFile("config").takeIf { it.exists() }?.let { f ->
            runCatching {
                val j = JSONObject(f.readText())
                fahrzeuge = strList(j.optJSONArray("fahrzeuge"))
                mitarbeiter = strList(j.optJSONArray("mitarbeiter"))
                strList(j.optJSONArray("funkgeraete")).takeIf { it.isNotEmpty() }?.let { funkgeraete = it }
                strList(j.optJSONArray("bodycams")).takeIf { it.isNotEmpty() }?.let { bodycams = it }
                j.optJSONArray("kategorien")?.let { a ->
                    val l = (0 until a.length()).map { i -> a.getJSONObject(i).let { o -> o.getString("name") to o.optBoolean("wichtig") } }
                    if (l.isNotEmpty()) kategorien = mitPerson(l)
                    // Foto je Art (Leitstelle: "Name; wichtig; foto"); ohne Angabe nur bei wichtigen Arten
                    fotoArten = (0 until a.length()).map { i -> a.getJSONObject(i) }
                        .filter { o -> o.optBoolean("foto", o.optBoolean("wichtig")) }.map { it.getString("name") }.toSet()
                }
                textVorschlaege = strList(j.optJSONArray("textbausteine"))
                benachrichtigen = strList(j.optJSONArray("benachrichtigen"))
                wichtigSofort = j.optBoolean("wichtigSofort", false)
                qrKey = j.optString("qrKey", qrKey)
                settingsHash = j.optString("appPasswortHash", "")
                adminHash = j.optString("adminPasswortHash", "")
                strList(j.optJSONArray("reviere")).takeIf { it.isNotEmpty() }?.let { reviere = it }
                vorwarnungMin = j.optInt("vorwarnungMin", 30)
                karenzMin = j.optInt("karenzMin", 10)
                nurFreigegeben = j.optBoolean("tagestouren", false)
            }
        }
        cacheFile("objekte").takeIf { it.exists() }?.let { f ->
            runCatching {
                val a = JSONArray(f.readText())
                objekte = (0 until a.length()).map { i ->
                    val o = a.getJSONObject(i)
                    val kps = o.optJSONArray("kontrollpunkte")
                    Objekt(
                        o.getString("id"), o.optString("name"), o.optString("adresse"),
                        if (kps == null) emptyList() else (0 until kps.length()).map { k ->
                            val kp = kps.getJSONObject(k)
                            Kp(kp.getString("id"), kp.optString("name"), kp.optString("standort"), kp.optString("tage"))
                        },
                        parseTermine(o.optJSONArray("termine")),
                        o.optString("hinweis"),
                        parseFenster(o.optJSONArray("zeitfenster")),
                        parsePlan(o.optJSONArray("plan")),
                        o.optBoolean("hausverbote", false),
                        o.optString("info"),
                        o.optInt("max_minuten", 0),
                    )
                }.associateBy { it.id }
            }
        }
        cacheFile("touren").takeIf { it.exists() }?.let { f ->
            runCatching {
                val a = JSONArray(f.readText())
                touren = (0 until a.length()).map { i ->
                    val t = a.getJSONObject(i)
                    Tour(t.getString("id"), t.optString("name"), t.opt("revier")?.toString()?.takeIf { it != "0" } ?: "", strList(t.optJSONArray("objekte")),
                        t.optJSONArray("verschluss")?.let { v -> (0 until v.length()).map { n -> v.getInt(n) }.toSet() } ?: emptySet(),
                        t.optJSONArray("aufschluss")?.let { v -> (0 until v.length()).map { n -> v.getInt(n) }.toSet() } ?: emptySet(),
                        t.optString("art").ifBlank { "Nacht" }, strList(t.optJSONArray("tage")).toSet(),
                        strList(t.optJSONArray("wochentage")).toSet(), t.optString("dienst"), fahrer = strList(t.optJSONArray("fahrer")),
                        infos = parseInfos(t.optJSONArray("infos"), strList(t.optJSONArray("objekte"))))
                }
                baseTouren = touren
            }
        }
        cacheFile("befehle").takeIf { it.exists() }?.let { f ->
            runCatching {
                val a = JSONArray(f.readText())
                befehle = (0 until a.length()).mapNotNull { i ->
                    val b = a.getJSONObject(i)
                    runCatching {
                        Befehl(b.getString("id"), b.getLong("zeit"), b.getString("typ"), b.optString("tourId"), b.optString("oid"),
                            b.optString("nach"), b.optString("fahrer"), b.optString("von"), b.optString("name"), b.optString("revier"))
                    }.getOrNull()
                }
            }
        }
        applyBefehle()
        tourAbgleichen()
        runCatching { hvLokalLaden() }
        runCatching { bsLokalLaden() }
    }

    // ------------------------------------------------------------------ Hausverbote
    var hausverbote by mutableStateOf<List<Hausverbot>>(emptyList())
    private val hvMutex = Mutex()
    private fun hvDir() = File(ctx.filesDir, "hausverbote").also { it.mkdirs() }

    // ------------------------------------------------------------------ PDF-Unterlagen je Objekt
    /** Ordnername wie in der Leitstelle (Nextcloud: Objektdokumente/<ID>/<Name>.pdf). */
    private fun dokId(oid: String) = oid.replace(Regex("[^\\p{L}\\p{N}_.\\- ]"), "_").trim().ifEmpty { "_" }
    private fun dokName(name: String) = name.substringAfterLast('/').substringAfterLast('\\')
    private fun dokDir(oid: String) = File(ctx.filesDir, "dokumente/" + dokId(oid))

    /** Schon geladene PDFs (auch ohne Netz verfügbar). */
    fun dokLokal(oid: String): List<String> =
        dokDir(oid).listFiles()?.map { it.name }?.filter { it.endsWith(".pdf", true) }?.sorted() ?: emptyList()

    /** PDFs eines Objekts laut Nextcloud; ohne Netz die schon geladenen. */
    suspend fun dokListe(oid: String): List<String> = withContext(Dispatchers.IO) {
        val d = dav()
        if (d != null) try {
            return@withContext d.listAlle("Objektdokumente/" + dokId(oid)).filter { it.endsWith(".pdf", true) }.sorted()
        } catch (_: Exception) {
            // kein Netz: gemerkte Kopien zeigen
        }
        dokLokal(oid)
    }

    /** Lädt die PDF frisch aus der Nextcloud; ohne Netz die gemerkte Kopie. null = nicht verfügbar. */
    suspend fun dokDatei(oid: String, name: String): File? = withContext(Dispatchers.IO) {
        val f = File(dokDir(oid), dokName(name))
        val d = dav()
        if (d != null) try {
            val b = d.get("Objektdokumente/" + dokId(oid) + "/" + dokName(name))
            if (b == null) { f.delete(); return@withContext null }   // inzwischen gelöscht
            f.parentFile?.mkdirs()
            f.writeBytes(b)
            return@withContext f
        } catch (_: Exception) {
            // kein Netz: gemerkte Kopie nehmen
        }
        if (f.exists()) f else null
    }
    private fun hvOutbox() = File(ctx.filesDir, "hv_outbox").also { it.mkdirs() }

    /** Foto eines Hausverbots auf dem Handy (zwischengespeichert oder noch nicht gesendet). */
    fun hvFoto(n: String): File? = listOf(File(hvDir(), n), File(hvOutbox(), n)).firstOrNull { it.exists() }

    private fun hvGesendet(): List<Hausverbot> = runCatching {
        val a = JSONArray(File(hvDir(), "liste.json").readText())
        (0 until a.length()).mapNotNull { i -> runCatching { Hausverbot.aus(a.getJSONObject(i)) }.getOrNull() }
    }.getOrDefault(emptyList())

    private fun hvListeSchreiben(l: List<Hausverbot>) =
        File(hvDir(), "liste.json").writeText(JSONArray(l.filter { !it.offen }.map { it.json() }).toString())

    /** Liste vom Handy laden; Abgelaufenes (auch nie Gesendetes) samt Fotos löschen. */
    private fun hvLokalLaden() {
        val heute = LocalDate.now()
        val offen = hvOutbox().listFiles { f -> f.extension == "json" }?.mapNotNull { f ->
            runCatching { Hausverbot.aus(JSONObject(f.readText()), true) }.getOrNull()
        } ?: emptyList()
        offen.filter { it.abgelaufen(heute) }.forEach { h ->
            h.fotos.forEach { File(hvOutbox(), it).delete() }
            File(hvOutbox(), "${h.id}.json").delete()
        }
        val alle = offen + hvGesendet().filter { g -> offen.none { it.id == g.id } }
        hausverbote = alle.filter { !it.abgelaufen(heute) }.sortedBy { it.bis }
        val brauche = hausverbote.flatMap { it.fotos }.toSet()
        hvDir().listFiles()?.filter { it.name != "liste.json" && it.name !in brauche }?.forEach { it.delete() }
    }

    private fun hvNoetig() = objekte.values.any { it.hausverbote } || hausverbote.isNotEmpty() ||
        (hvOutbox().listFiles()?.isNotEmpty() ?: false)

    private fun jetztText() = OffsetDateTime.now().format(DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ssXXX"))

    private fun hvVon(): String {
        val s = session
        return listOf(s?.fahrer ?: lastVal("fahrer"), s?.beifahrer ?: "").filter { it.isNotBlank() }.joinToString(" / ")
    }

    /** Noch nicht gesendete Hausverbote hochladen: erst JSON, dann Fotos (Foto ohne JSON = Überbleibsel, wird gelöscht). */
    private suspend fun hvSenden(d: Dav) = hvMutex.withLock {
        val out = hvOutbox()
        for (jf in out.listFiles { f -> f.extension == "json" }?.sortedBy { it.name } ?: emptyList()) {
            val h = Hausverbot.aus(JSONObject(jf.readText()))
            d.put("Hausverbote/${jf.name}", h.json().toString().toByteArray(), "application/json")
            for (n in h.fotos) File(out, n).takeIf { it.exists() }?.let { d.put("Hausverbote/$n", it.readBytes(), "image/jpeg") }
            for (n in h.fotos) File(out, n).takeIf { it.exists() }?.let { it.copyTo(File(hvDir(), n), true); it.delete() }
            hvListeSchreiben(hvGesendet().filter { it.id != h.id } + h)
            jf.delete()
        }
        hvLokalLaden()
    }

    /** Hausverbote aus der Nextcloud holen; Abgelaufenes wird dort und auf dem Handy gelöscht. false = offline. */
    suspend fun hvAktualisieren(): Boolean = withContext(Dispatchers.IO) {
        val d = dav() ?: return@withContext false
        try {
            hvSenden(d)
            val names = d.listAlle("Hausverbote")
            val heute = LocalDate.now()
            val liste = mutableListOf<Hausverbot>()
            val jsons = names.filter { it.endsWith(".json") }
            val jsonIds = jsons.map { it.removeSuffix(".json") }.toSet()
            for (n in jsons) {
                val raw = d.get("Hausverbote/$n") ?: continue
                val h = runCatching { Hausverbot.aus(JSONObject(String(raw))).copy(id = n.removeSuffix(".json")) }.getOrNull() ?: continue
                if (h.abgelaufen(heute)) {
                    names.filter { it.endsWith(".jpg") && Hausverbot.fotoId(it) == h.id }.forEach { d.delete("Hausverbote/$it") }
                    d.delete("Hausverbote/$n")
                } else liste.add(h)
            }
            names.filter { it.endsWith(".jpg") && Hausverbot.fotoId(it) !in jsonIds }.forEach { d.delete("Hausverbote/$it") }
            for (h in liste) for (f in h.fotos) {
                val lf = File(hvDir(), f)
                if (!lf.exists() && f in names) d.get("Hausverbote/$f")?.let { lf.writeBytes(it) }
            }
            hvListeSchreiben(liste)
            hvLokalLaden()
            true
        } catch (e: Exception) {
            false
        }
    }

    /** Neues Hausverbot (geht auch offline – wird gesendet, sobald Internet da ist). Ins Wachbuch: nur Datum und Grund. */
    fun hvErteilen(oid: String, name: String, beschreibung: String, grund: String, bis: LocalDate, fotos: List<File>) {
        val id = "HV" + LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMddHHmmss")) + UUID.randomUUID().toString().take(4)
        val out = hvOutbox()
        val namen = fotos.mapIndexed { i, f ->
            val n = "${id}_${i + 1}.jpg"
            processPhoto(f, File(out, n))
            f.delete()
            n
        }
        val h = Hausverbot(id, oid, objekte[oid]?.name ?: session?.namen?.get(oid) ?: "", name.trim(), beschreibung.trim(),
            grund.trim(), bis.toString(), jetztText(), hvVon(), namen, true)
        File(out, "$id.json").writeText(h.json().toString())
        hvLokalLaden()
        // addEvent startet das Senden – dabei geht auch das Hausverbot mit
        addEvent("vorkommnis", objekt = oid, kategorie = "Hausverbot erteilt",
            text = "gültig bis ${h.bisText()}" + (if (grund.isNotBlank()) " – Grund: ${grund.trim()}" else ""))
    }

    /** Hausverbot ändern / verlängern / Fotos ergänzen (nur mit Internet). Fehlermeldung oder null. */
    suspend fun hvAendern(h: Hausverbot, name: String, beschreibung: String, grund: String, bis: LocalDate, neueFotos: List<File>): String? =
        withContext(Dispatchers.IO) {
            if (h.offen) return@withContext "Dieses Hausverbot ist noch nicht gesendet. Bitte warten, bis Internet da ist, dann ändern."
            val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
            var nr = h.fotos.mapNotNull { Regex("_(\\d+)\\.jpg$").find(it)?.groupValues?.get(1)?.toIntOrNull() }.maxOrNull() ?: 0
            val neu = neueFotos.map { f ->
                nr += 1
                val n = "${h.id}_$nr.jpg"
                processPhoto(f, File(hvDir(), n))
                n
            }
            val h2 = h.copy(name = name.trim(), beschreibung = beschreibung.trim(), grund = grund.trim(), bis = bis.toString(),
                fotos = h.fotos + neu)
            try {
                d.put("Hausverbote/${h.id}.json", h2.json().put("geaendert", jetztText()).put("geaendertVon", hvVon()).toString()
                    .toByteArray(), "application/json")
                neu.forEach { n -> d.put("Hausverbote/$n", File(hvDir(), n).readBytes(), "image/jpeg") }
            } catch (e: Exception) {
                neu.forEach { File(hvDir(), it).delete() }
                return@withContext "Keine Verbindung – die Änderung wurde NICHT gespeichert."
            }
            neueFotos.forEach { it.delete() }
            hvListeSchreiben(hvGesendet().filter { it.id != h.id } + h2)
            hvLokalLaden()
            null
        }

    /** Hausverbot aufheben: Eintrag und Fotos endgültig löschen. Fehlermeldung oder null. */
    suspend fun hvAufheben(h: Hausverbot): String? = withContext(Dispatchers.IO) {
        if (h.offen) {
            hvMutex.withLock {
                h.fotos.forEach { File(hvOutbox(), it).delete() }
                File(hvOutbox(), "${h.id}.json").delete()
            }
            if (hvGesendet().none { it.id == h.id }) {
                hvLokalLaden()
                return@withContext null
            }
        }
        val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
        try {
            h.fotos.forEach { d.delete("Hausverbote/$it") }
            d.delete("Hausverbote/${h.id}.json")
        } catch (e: Exception) {
            return@withContext "Keine Verbindung – das Hausverbot wurde NICHT aufgehoben."
        }
        hvListeSchreiben(hvGesendet().filter { it.id != h.id })
        hvLokalLaden()
        null
    }

    // ------------------------------------------------------------------ Besonderheiten (seit 01.12.2026)
    var besonderheiten by mutableStateOf<List<Besonderheit>>(emptyList())
    private val bsMutex = Mutex()
    private fun bsOutbox() = File(ctx.filesDir, "bs_outbox").also { it.mkdirs() }
    private fun bsCache() = File(ctx.filesDir, "cache_besonderheiten.json")

    /** Jetzt gültige Besonderheiten eines Objekts. */
    fun besonderheitenFuer(oid: String): List<Besonderheit> = besonderheiten.filter { it.objekt == oid && it.gilt() }

    /** Für heute geänderte Objektzeiten (neueste Änderung) oder null = die festen Zeiten gelten. */
    fun zeitenHeute(oid: String): String? = besonderheitenFuer(oid).filter { it.zeiten.isNotBlank() }
        .maxByOrNull { it.erstellt }?.zeiten

    /** Feste Objektzeiten (zeitfenster) für heute als Text, z. B. "18:00–22:00, 06:00–08:00". */
    fun zeitenStandard(o: Objekt?): String = o?.fenster
        ?.filter { it.tage.isEmpty() || LocalDate.now().dayOfWeek.value in it.tage }
        ?.joinToString(", ") { "${it.von}–${it.bis}" } ?: ""

    private fun bsLokalLaden() {
        val offen = bsOutbox().listFiles { f -> f.extension == "json" }?.mapNotNull { f ->
            runCatching { Besonderheit.aus(JSONObject(f.readText()), true) }.getOrNull()
        } ?: emptyList()
        val gesendet = runCatching {
            val a = JSONArray(bsCache().readText())
            (0 until a.length()).mapNotNull { i -> runCatching { Besonderheit.aus(a.getJSONObject(i)) }.getOrNull() }
        }.getOrDefault(emptyList())
        besonderheiten = (offen + gesendet.filter { g -> offen.none { it.id == g.id } }).sortedBy { it.bis }
    }

    /** Senden + neu laden (bei jedem Abgleich). */
    private suspend fun bsAktualisieren(d: Dav) = bsMutex.withLock {
        for (jf in bsOutbox().listFiles { f -> f.extension == "json" }?.sortedBy { it.name } ?: emptyList()) {
            d.put("Besonderheiten/${jf.name}", jf.readBytes(), "application/json")
            jf.delete()
        }
        val liste = JSONArray()
        for (n in d.listNames("Besonderheiten")) {
            val raw = d.get("Besonderheiten/$n") ?: continue
            runCatching { liste.put(JSONObject(String(raw)).put("id", n.removeSuffix(".json"))) }
        }
        bsCache().writeText(liste.toString())
        bsLokalLaden()
    }

    /** Neue Besonderheit von der Streife (geht auch offline). Die Leitstelle sieht sie zur Prüfung, dazu ein Wachbuch-Eintrag. */
    fun bsEintragen(oid: String, text: String, bis: LocalDate, zeiten: String = "") {
        val id = "BS" + LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMddHHmmss")) + UUID.randomUUID().toString().take(4)
        val b = Besonderheit(id, oid, objekte[oid]?.name ?: session?.namen?.get(oid) ?: "", text.trim(), LocalDate.now().toString(),
            bis.toString(), jetztText(), hvVon(), "App", "", true, zeiten.trim())
        File(bsOutbox(), "$id.json").writeText(b.json().toString())
        gemeldetMerken(setOf("bs:$id"))
        bsLokalLaden()
        if (zeiten.isNotBlank()) addEvent("vorkommnis", objekt = oid, kategorie = "Objektzeiten heute geändert", text = b.text)
        else addEvent("vorkommnis", objekt = oid, kategorie = "Besonderheit eingetragen", text = "${b.text} (gilt bis ${b.bisText()})")
    }

    // ------------------------------------------------------------------ Durchsagen der Leitstelle
    /** Kurzfristige Info der Leitstelle (Nextcloud Durchsagen/<id>.json), gilt für alle, einen Fahrer oder eine Tour
     *  (revier nur noch in Durchsagen von vor der Umstellung). */
    data class Durchsage(val id: String, val zeit: Long, val text: String, val revier: String, val von: String,
                         val fahrer: String = "", val tour: String = "")

    /** Noch nicht bestätigte Durchsagen – die Oberfläche zeigt die erste als Popup, bis „Gelesen“ gedrückt wird. */
    var offeneDurchsagen by mutableStateOf<List<Durchsage>>(emptyList())
    private const val DURCHSAGE_GUELTIG_MS = 12 * 3600_000L
    private fun durchsagenGelesen(): Set<String> = prefs.getStringSet("ds_gelesen", emptySet()) ?: emptySet()

    /** Sofortige und zeitgesteuerte Durchsagen (ältere App-Versionen kennen nur den ersten Ordner). */
    private val DURCHSAGE_ORDNER = listOf("Durchsagen", "DurchsagenGeplant")

    /** Alle 30 Sekunden: Durchsagen holen und merken, für geplante einen Wecker stellen, fällige zeigen. */
    suspend fun durchsagenHolen() = withContext(Dispatchers.IO) {
        val d = dav() ?: return@withContext
        try {
            val grenze = System.currentTimeMillis() - DURCHSAGE_GUELTIG_MS
            val gelesen = durchsagenGelesen()
            val bekannt = durchsagenGemerkt().associateBy { it.id }
            val liste = mutableListOf<Durchsage>()
            for (ordner in DURCHSAGE_ORDNER) for (n in d.listNames(ordner)) {
                val id = n.removeSuffix(".json")
                val z = durchsageZeit(id) ?: continue   // die Zeit steckt im Dateinamen: DS + yyyyMMddHHmmss + Kennung
                if (id in gelesen || z < grenze) continue
                val ds = bekannt[id] ?: runCatching {
                    val j = JSONObject(String(d.get("$ordner/$n") ?: return@runCatching null))
                    Durchsage(id, z, j.optString("text").trim(), j.optString("revier"), j.optString("von"), j.optString("fahrer"), j.optString("tour"))
                }.getOrNull() ?: continue
                if (ds.text.isNotEmpty()) liste.add(ds)
            }
            val arr = JSONArray()
            for (ds in liste) arr.put(JSONObject().put("id", ds.id).put("text", ds.text).put("revier", ds.revier).put("von", ds.von)
                .put("fahrer", ds.fahrer).put("tour", ds.tour))
            prefs.edit().putString("ds_liste", arr.toString()).apply()
            durchsagenWecker()
        } catch (_: Exception) {
            // offline: die zuletzt geholten gelten weiter
        }
        durchsagenZeigen()
    }

    private fun durchsagenGemerkt(): List<Durchsage> = runCatching {
        val a = JSONArray(prefs.getString("ds_liste", "[]"))
        (0 until a.length()).mapNotNull { i ->
            val j = a.getJSONObject(i)
            durchsageZeit(j.getString("id"))?.let { Durchsage(j.getString("id"), it, j.getString("text"), j.optString("revier"), j.optString("von"), j.optString("fahrer"), j.optString("tour")) }
        }
    }.getOrDefault(emptyList())

    private fun durchsagenFuerMich(): List<Durchsage> {
        val s = session
        val mein = s?.revier ?: revier
        val gelesen = durchsagenGelesen()
        // an einen Fahrer oder eine Tour gerichtet: erst, wenn dieses Handy damit unterwegs ist (Abruf alle 30 Sekunden prüft erneut)
        return durchsagenGemerkt().filter {
            it.id !in gelesen && (it.revier.isEmpty() || mein.isEmpty() || it.revier == mein) &&
                (it.fahrer.isEmpty() || it.fahrer == s?.fahrer || it.fahrer == s?.beifahrer) && (it.tour.isEmpty() || it.tour == s?.tourName)
        }
    }

    /** Fällige Durchsagen als Popup anbieten und neue als Benachrichtigung melden (Abruf oder Wecker, auch offline). */
    @Synchronized
    fun durchsagenZeigen() {
        val jetzt = System.currentTimeMillis()
        val liste = durchsagenFuerMich().filter { it.zeit in (jetzt - DURCHSAGE_GUELTIG_MS)..jetzt }
        val alt = gemeldet() ?: emptySet()
        val neu = liste.filter { "ds:${it.id}" !in alt }
        if (neu.isNotEmpty()) {
            hinweisMelden(ctx, "📢 Durchsage der Leitstelle", neu.joinToString("\n") { it.text })
            gemeldetMerken(neu.map { "ds:${it.id}" }.toSet())
        }
        offeneDurchsagen = liste.sortedBy { it.zeit }
    }

    /** Je geplanter Durchsage einen Wecker stellen (meldet auch bei geschlossener App); zurückgenommene abbestellen. */
    fun durchsagenWecker() {
        val am = ctx.getSystemService(Context.ALARM_SERVICE) as android.app.AlarmManager
        fun wecker(id: String) = android.app.PendingIntent.getBroadcast(
            ctx, id.hashCode(), android.content.Intent(ctx, TerminReceiver::class.java).setAction(TerminReceiver.DURCHSAGE),
            android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val kommend = durchsagenFuerMich().filter { it.zeit > System.currentTimeMillis() }
        val ids = kommend.map { it.id }.toSet()
        for (id in (prefs.getStringSet("ds_wecker", emptySet()) ?: emptySet()) - ids) am.cancel(wecker(id))
        for (ds in kommend) {
            if (android.os.Build.VERSION.SDK_INT < 31 || am.canScheduleExactAlarms())
                am.setExactAndAllowWhileIdle(android.app.AlarmManager.RTC_WAKEUP, ds.zeit, wecker(ds.id))
            else am.setAndAllowWhileIdle(android.app.AlarmManager.RTC_WAKEUP, ds.zeit, wecker(ds.id))
        }
        prefs.edit().putStringSet("ds_wecker", ids).apply()
    }

    /** „Gelesen“: nicht mehr anzeigen und der Leitstelle melden (Ereignis, das mit den anderen gesendet wird). */
    fun durchsageGelesen(ds: Durchsage) {
        prefs.edit().putStringSet("ds_gelesen", durchsagenGelesen() + ds.id).apply()
        offeneDurchsagen = offeneDurchsagen.filter { it.id != ds.id }
        val wer = session?.fahrer?.ifBlank { null } ?: lastVal("fahrer")
        addEvent("durchsage_gelesen", text = "Durchsage gelesen: ${ds.text.take(80)}", extra = mapOf("durchsage" to ds.id))
        // Quittung für die Gelesen-Liste im Admin-Bereich (best effort; das Ereignis oben bleibt der verlässliche Weg)
        scope.launch(Dispatchers.IO) {
            runCatching {
                val j = JSONObject().put("id", ds.id).put("fahrer", wer).put("zeit", System.currentTimeMillis())
                dav()?.put("DurchsagenGelesen/${ds.id}_${UUID.randomUUID().toString().take(6)}.json", j.toString().toByteArray(), "application/json")
            }
        }
    }

    // ---- Admin: Durchsage senden und Gelesen-Liste
    class DurchsageStand(val id: String, val zeit: Long, val text: String, val an: String, val gelesen: List<Pair<String, Long>>)

    var adminDurchsagen by mutableStateOf<List<DurchsageStand>>(emptyList())
    private const val DURCHSAGE_AUFBEWAHREN_MS = 2 * 24 * 3600_000L

    private fun durchsageZeit(id: String): Long? = if (id.length < 16 || !id.startsWith("DS")) null else runCatching {
        LocalDateTime.parse(id.substring(2, 16), DateTimeFormatter.ofPattern("yyyyMMddHHmmss"))
            .atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
    }.getOrNull()

    /** Durchsage an alle (fahrer leer) oder einen Fahrer schreiben – gleiche Datei wie in der Leitstelle. Fehlermeldung oder null. */
    suspend fun sendeDurchsage(text: String, fahrer: String): String? = withContext(Dispatchers.IO) {
        val t = text.trim()
        if (t.isEmpty()) return@withContext "Bitte einen Text eingeben."
        val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
        val jetzt = OffsetDateTime.now()
        val id = "DS" + jetzt.format(DateTimeFormatter.ofPattern("yyyyMMddHHmmss")) + UUID.randomUUID().toString().take(4)
        val j = JSONObject().put("id", id).put("zeit", jetzt.format(DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ssXXX")))
            .put("text", t).put("revier", "").put("fahrer", fahrer).put("tour", "").put("von", "Admin-App")
        try {
            d.put("Durchsagen/$id.json", j.toString().toByteArray(), "application/json")
        } catch (e: Exception) {
            return@withContext "Keine Verbindung – Durchsage wurde NICHT gesendet."
        }
        // das eigene Handy soll sie nicht als Popup zeigen
        prefs.edit().putStringSet("ds_gelesen", durchsagenGelesen() + id).apply()
        null
    }

    /** Admin: Durchsagen der letzten 2 Tage mit den Fahrern, die „Gelesen“ gedrückt haben; ältere werden gelöscht. */
    suspend fun ladeDurchsagenStand(): String? = withContext(Dispatchers.IO) {
        val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
        try {
            val grenze = System.currentTimeMillis() - DURCHSAGE_AUFBEWAHREN_MS
            val quittungen = d.listNames("DurchsagenGelesen")
            for (n in quittungen) if ((durchsageZeit(n.substringBefore('_')) ?: continue) < grenze) runCatching { d.delete("DurchsagenGelesen/$n") }
            val neu = mutableListOf<DurchsageStand>()
            for (ordner in DURCHSAGE_ORDNER) for (n in d.listNames(ordner)) {
                val id = n.removeSuffix(".json")
                val z = durchsageZeit(id) ?: continue
                if (z < grenze) continue
                val j = runCatching { JSONObject(String(d.get("$ordner/$n") ?: return@runCatching null)) }.getOrNull() ?: continue
                val gelesen = quittungen.filter { it.startsWith(id + "_") }.mapNotNull { q ->
                    runCatching {
                        val r = JSONObject(String(d.get("DurchsagenGelesen/$q") ?: return@runCatching null))
                        r.optString("fahrer").ifBlank { "?" } to r.optLong("zeit")
                    }.getOrNull()
                }.sortedBy { it.second }
                val an = when {
                    j.optString("fahrer").isNotBlank() -> "Fahrer ${j.optString("fahrer")}"
                    j.optString("tour").isNotBlank() -> "Tour ${j.optString("tour")}"
                    j.optString("revier").isNotBlank() -> "Revier ${j.optString("revier")}"
                    else -> "alle Streifen"
                }
                neu.add(DurchsageStand(id, z, j.optString("text"), an, gelesen))
            }
            adminDurchsagen = neu.sortedByDescending { it.zeit }.take(10)
            null
        } catch (e: Exception) {
            "Keine Verbindung"
        }
    }

    // ------------------------------------------------------------------ Benachrichtigung bei spontanen Änderungen
    /** Info der Leitstelle für den n-ten Besuch eines Objekts der laufenden Tour – immer der aktuelle Stand, auch während der Fahrt. */
    fun stoppInfo(oid: String, besuchNr: Int): String? {
        val s = session ?: return null
        return touren.firstOrNull { it.id == s.tourId }?.infos?.get("$oid#$besuchNr")
    }

    private fun gemeldet(): Set<String>? = prefs.getStringSet("gemeldet", null)
    private fun gemeldetMerken(neu: Set<String>) {
        prefs.edit().putStringSet("gemeldet", ((gemeldet() ?: emptySet()) + neu).toSet()).apply()
    }

    /** Neue Besonderheiten / geänderte Hinweise bei Objekten der laufenden Tour (ohne Tour: aller heutigen Touren)
     *  als Handy-Benachrichtigung melden. Beim allerersten Mal nur merken. */
    private fun aenderungenMelden() {
        val s = session
        val oids = (s?.objekte ?: tourenJetzt().flatMap { it.objekte }).toSet()
        if (oids.isEmpty()) return
        val meldungen = mutableListOf<Pair<String, String>>()
        val schluessel = mutableSetOf<String>()
        for (b in besonderheiten.filter { it.objekt in oids && it.gilt() }) {
            schluessel.add("bs:${b.id}")
            meldungen.add("bs:${b.id}" to "${b.objekt} ${objekte[b.objekt]?.name ?: b.objektName}: ${b.text} (bis ${b.bisText()})")
        }
        for (oid in oids) {
            val h = objekte[oid]?.hinweis?.takeIf { it.isNotBlank() } ?: continue
            val k = "hw:$oid:${h.hashCode()}"
            schluessel.add(k)
            meldungen.add(k to "$oid ${objekte[oid]?.name ?: ""}: $h")
        }
        for (t in if (s != null) touren.filter { it.id == s.tourId } else tourenJetzt()) for ((stopp, text) in t.infos) {
            val oid = stopp.substringBeforeLast("#")
            val k = "si:${t.id}:$stopp:${text.hashCode()}"
            schluessel.add(k)
            meldungen.add(k to "${t.name}, $oid ${objekte[oid]?.name ?: ""}: $text")
        }
        val alt = gemeldet()
        if (alt != null) {
            val neu = meldungen.filter { it.first !in alt }
            if (neu.isNotEmpty()) hinweisMelden(ctx, "⚠ Besonderheit beachten", neu.joinToString("\n") { it.second })
        }
        gemeldetMerken(schluessel)
    }

    private fun aktuelleBefehle(): List<Befehl> {
        val grenze = System.currentTimeMillis() - BEFEHL_GUELTIG_MS
        return befehle.filter { it.zeit >= grenze }.sortedBy { it.zeit }
    }

    /** Admin-Änderungen auf die Touren legen und in eine laufende Kontrolle übernehmen. */
    private fun applyBefehle() {
        val cmds = aktuelleBefehle()
        // vom Administrator neu angelegte Touren (nur 20 Std gültig) kommen hinter die Touren aus touren.json
        val neue = cmds.filter { it.typ == "tour_neu" }.map { b ->
            Tour(b.tourId, b.name, b.revier, b.oid.split(",").map { it.trim() }.filter { it.isNotEmpty() }, admin = true)
        }
        val basis = baseTouren + neue.filter { n -> baseTouren.none { it.id == n.id } }
        val ids = basis.associate { it.id to it.objekte.toMutableList() }
        val vs = basis.associate { it.id to it.verschluss.toMutableSet() }
        val au = basis.associate { it.id to it.aufschluss.toMutableSet() }
        val infos = basis.associate { it.id to it.infos.toMutableMap() }
        val zu = mutableMapOf<String, String>()
        for (b in cmds) {
            when (b.typ) {
                "zuweisen" -> zu[b.tourId] = b.fahrer
                "entfernen", "verschieben" -> {
                    val l = ids[b.tourId]
                    var info: String? = null
                    if (l != null) {
                        val i = removeLast(l, b.oid, 0)
                        if (i >= 0) {
                            for (v in listOf(vs[b.tourId]!!, au[b.tourId]!!)) {
                                val neu = v.filter { it != i }.map { if (it > i) it - 1 else it }
                                v.clear(); v.addAll(neu)
                            }
                            info = infos[b.tourId]?.remove("${b.oid}#${l.count { it == b.oid } + 1}")
                        }
                    }
                    if (b.typ == "verschieben") ids[b.nach]?.let { z ->
                        z.add(b.oid)
                        info?.let { infos[b.nach]?.put("${b.oid}#${z.count { it == b.oid }}", it) }   // Info wandert mit
                    }
                }
                "hinzufuegen" -> ids[b.tourId]?.add(b.oid)
            }
        }
        zuweisungen = zu
        touren = basis.map { it.copy(objekte = ids[it.id] ?: it.objekte, verschluss = vs[it.id] ?: it.verschluss,
            aufschluss = au[it.id] ?: it.aufschluss, infos = infos[it.id] ?: it.infos) }
        applySession(cmds)
    }

    /** Änderungen an der Tour in touren.json (Leitstelle) in die laufende Kontrolle übernehmen:
     *  neue Objekte kommen hinten dazu, entfernte verschwinden – aber nur, wenn sie noch nicht angefahren wurden. */
    private fun tourAbgleichen() {
        val s = session ?: return
        if (s.tourId.isEmpty()) return
        val t = baseTouren.firstOrNull { it.id == s.tourId } ?: return
        val alt = s.tourStand
        if (alt == null) { session = s.copy(tourStand = t.objekte); persistSession(); return }  // erste Version: nur merken
        if (alt == t.objekte) return
        val l = s.objekte.toMutableList()
        var verschluss = s.verschluss
        var aufschluss = s.aufschluss
        // entfernt: je fehlendem Vorkommen das letzte noch offene entfernen
        for (oid in alt.distinct()) {
            repeat(maxOf(0, alt.count { it == oid } - t.objekte.count { it == oid })) {
                val i = removeLast(l, oid, s.besuche[oid] ?: 0)
                if (i >= 0) {
                    val key = "$oid#${l.count { it == oid } + 1}"
                    verschluss = verschluss - key
                    aufschluss = aufschluss - key
                }
            }
        }
        // neu: hinten anhängen; 🔒/🔓 der Tour für neue Stopps übernehmen
        val neueMarks = mutableListOf<Pair<String, String>>()
        for ((i, oid) in t.objekte.withIndex()) {
            val n = t.objekte.subList(0, i + 1).count { it == oid }
            if (n > alt.count { it == oid } && n > l.count { it == oid }) {
                l.add(oid)
                if (i in t.verschluss) neueMarks.add("zu" to oid)
                if (i in t.aufschluss) neueMarks.add("auf" to oid)
            }
        }
        for ((art, oid) in neueMarks) {
            val o = objekte[oid]
            if (o != null && o.plan.isNotEmpty() && planHeute(o).none { it.art == art }) continue
            val key = "$oid#${l.count { it == oid }}"
            if (art == "zu") verschluss = verschluss + key else aufschluss = aufschluss + key
        }
        session = s.copy(objekte = l, verschluss = verschluss, aufschluss = aufschluss, tourStand = t.objekte,
            markiertZu = s.markiertZu + t.verschluss.mapNotNull { t.objekte.getOrNull(it) })
        persistSession()
        scheduleTermine()
        status = "Tour um ${LocalDateTime.now().format(DateTimeFormatter.ofPattern("HH:mm"))} geändert (Leitstelle)"
        val dazu = l.size - s.objekte.size
        val neuIds = t.objekte.filter { it !in s.objekte }.distinct()
        if (neuIds.isNotEmpty()) hinweisMelden(ctx, "🚗 Tour geändert", "Neu in der Tour: " + neuIds.joinToString(", ") { oid ->
            oid + (objekte[oid]?.name?.let { " $it" } ?: "") + (objekte[oid]?.hinweis?.takeIf { it.isNotBlank() }?.let { " – ⚠ $it" } ?: "") +
                besonderheitenFuer(oid).joinToString("") { " – ⚠ ${it.text}" }
        }) else if (dazu < 0) hinweisMelden(ctx, "🚗 Tour geändert", "Die Leitstelle hat Objekte aus Ihrer Tour genommen.")
    }

    private fun applySession(cmds: List<Befehl>) {
        val s = session ?: return
        if (s.tourId.isEmpty()) return
        val neu = cmds.filter { it.id !in s.cmds && it.typ != "zuweisen" && (it.tourId == s.tourId || it.nach == s.tourId) }
        val alle = cmds.map { it.id }.toSet()
        if (neu.isEmpty()) {
            if (alle != s.cmds) { session = s.copy(cmds = s.cmds + alle); persistSession() }
            return
        }
        val l = s.objekte.toMutableList()
        var verschluss = s.verschluss
        var aufschluss = s.aufschluss
        for (b in neu) {
            if (b.typ in listOf("entfernen", "verschieben") && b.tourId == s.tourId) {
                val i = removeLast(l, b.oid, s.besuche[b.oid] ?: 0)
                if (i >= 0) {
                    val key = "${b.oid}#${l.count { it == b.oid } + 1}"
                    verschluss = verschluss - key
                    aufschluss = aufschluss - key
                }
            }
            if (b.typ == "hinzufuegen" && b.tourId == s.tourId) l.add(b.oid)
            if (b.typ == "verschieben" && b.nach == s.tourId) l.add(b.oid)
        }
        session = s.copy(objekte = l, verschluss = verschluss, aufschluss = aufschluss, cmds = s.cmds + alle)
        persistSession()
    }

    /** Admin-Änderung sofort in Nextcloud ablegen (nur online). Gibt eine Fehlermeldung oder null zurück. */
    suspend fun sendeBefehl(typ: String, tourId: String, oid: String = "", nach: String = "", fahrer: String = "",
                            name: String = "", revier: String = ""): String? =
        withContext(Dispatchers.IO) {
            val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
            val b = Befehl(UUID.randomUUID().toString().take(8), System.currentTimeMillis(), typ, tourId, oid, nach, fahrer, lastVal("fahrer"), name, revier)
            try {
                d.put("Aenderungen/${b.zeit}_${b.id}.json", befehlJson(b).toString().toByteArray(), "application/json")
            } catch (e: Exception) {
                return@withContext "Keine Verbindung – Änderung wurde NICHT gesendet."
            }
            befehle = befehle + b
            cacheFile("befehle").writeText(JSONArray(befehle.map { befehlJson(it) }).toString())
            applyBefehle()
            null
        }

    private fun befehlJson(b: Befehl) = JSONObject().put("id", b.id).put("zeit", b.zeit).put("typ", b.typ).put("tourId", b.tourId)
        .put("oid", b.oid).put("nach", b.nach).put("fahrer", b.fahrer).put("von", b.von).put("name", b.name).put("revier", b.revier)

    private suspend fun ladeBefehle(d: Dav) {
        val grenze = System.currentTimeMillis() - BEFEHL_GUELTIG_MS
        val out = JSONArray()
        for (n in d.listNames("Aenderungen")) {
            val t = n.substringBefore('_').toLongOrNull() ?: continue
            if (t < grenze) continue
            d.get("Aenderungen/$n")?.let { runCatching { out.put(JSONObject(String(it))) } }
        }
        cacheFile("befehle").writeText(out.toString())
    }

    fun versionName(): String = try {
        ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName ?: ""
    } catch (_: Exception) { "" }

    suspend fun refresh() = withContext(Dispatchers.IO) {
        val d = dav()
        if (d == null) {
            status = "Nextcloud nicht eingerichtet"
            return@withContext
        }
        try {
            for (n in listOf("config", "objekte", "touren")) {
                d.get("$n.json")?.let { cacheFile(n).writeBytes(it) }
            }
            runCatching { ladeBefehle(d) }
            loadCache()
            if (hvNoetig()) hvAktualisieren()
            runCatching { bsAktualisieren(d) }
            aenderungenMelden()
            if (!status.startsWith("Tour um")) status = "Daten aktualisiert"
        } catch (e: Exception) {
            status = "Offline – gespeicherte Daten werden genutzt"
        }
    }

    // ------------------------------------------------------------------ Admin: Stammdaten ändern
    /** Liest config.json/objekte.json mit ETag, ändert sie und schreibt nur, wenn niemand dazwischen geschrieben hat
     *  (sonst neu lesen und noch einmal). Die Leitstelle führt die Änderung bei ihrem Abgleich mit eigenen zusammen.
     *  Gibt eine Fehlermeldung oder null zurück. */
    private suspend fun stammdateiAendern(name: String, aendern: (String) -> String?): String? = withContext(Dispatchers.IO) {
        val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
        try {
            repeat(4) {
                val (raw, etag) = d.getMitEtag(name)
                if (raw == null || etag == null) return@withContext "$name nicht in der Nextcloud gefunden"
                val neu = aendern(String(raw, Charsets.UTF_8)) ?: return@withContext "Änderung nicht möglich"
                if (d.putWennUnveraendert(name, neu.toByteArray(Charsets.UTF_8), etag)) {
                    cacheFile(name.removeSuffix(".json")).writeText(neu)
                    loadCache()
                    return@withContext null
                }
            }
            "Die Datei wird gerade von einem anderen Gerät geändert – bitte gleich noch einmal versuchen."
        } catch (e: Exception) {
            "Keine Verbindung – Änderung wurde NICHT gespeichert."
        }
    }

    /** Vorkommnis-Arten (Name, wichtig, Foto) und Textbausteine für alle Handys und die Leitstelle speichern. */
    suspend fun vorgabenSpeichern(arten: List<Triple<String, Boolean, Boolean>>, bausteine: List<String>): String? {
        val a = arten.map { it.copy(first = it.first.trim()) }.filter { it.first.isNotEmpty() }
        if (a.isEmpty()) return "Mindestens eine Vorkommnis-Art angeben."
        return stammdateiAendern("config.json") { txt ->
            val j = JSONObject(txt)
            j.put("kategorien", JSONArray(a.map { (n, w, f) -> JSONObject().put("name", n).put("wichtig", w).put("foto", f) }))
            j.put("textbausteine", JSONArray(bausteine.map { it.trim() }.filter { it.isNotEmpty() }))
            j.toString(1)
        }
    }

    /** Ein Objekt in objekte.json ändern (nur dieses Objekt, nur die angegebenen Felder). */
    private suspend fun objektAendern(oid: String, aendern: (JSONObject) -> Unit): String? =
        stammdateiAendern("objekte.json") { txt ->
            val a = JSONArray(txt)
            val o = (0 until a.length()).map { a.getJSONObject(it) }.firstOrNull { it.optString("id") == oid }
                ?: return@stammdateiAendern null
            aendern(o)
            a.toString(1)
        }

    /** Objekt-Info / Kurzanleitung speichern. */
    suspend fun objektInfoSpeichern(oid: String, info: String): String? =
        if (objekte[oid] == null) "Objekt $oid steht nicht in der Objektliste (Leitstelle)."
        else objektAendern(oid) { it.put("info", info.trim()) }

    /** Verschließ-Zeiten im Tagesplan setzen: alle bisherigen „zu“-Einträge werden durch die angegebenen ersetzt
     *  (Uhrzeit HH:MM, Wochentage 1..7, leer = täglich). Andere Einträge (Kontrolle, Aufschließen …) bleiben. */
    suspend fun verschliessenSpeichern(oid: String, zeiten: List<Pair<String, List<Int>>>): String? {
        if (objekte[oid] == null) return "Objekt $oid steht nicht in der Objektliste (Leitstelle)."
        val namen = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
        return objektAendern(oid) { o ->
            val alt = o.optJSONArray("plan") ?: JSONArray()
            fun einfach(v: JSONObject) = listOf("datum", "saison", "text", "bis").all { v.optString(it).isEmpty() } &&
                (v.optJSONArray("monate")?.length() ?: 0) == 0
            val behalten = (0 until alt.length()).mapNotNull { alt.optJSONObject(it) }
                .filter { it.optString("art", "zu").ifBlank { "zu" } != "zu" || !einfach(it) }
            val neu = zeiten.map { (z, tage) ->
                JSONObject().put("art", "zu").put("anzahl", 1).put("zeit", z)
                    .put("tage", JSONArray(tage.sorted().map { namen[it - 1] }))
            }
            o.put("plan", JSONArray(behalten + neu))
        }
    }

    // ------------------------------------------------------------------ Einsatz
    fun startEinsatz(tour: Tour?, fahrer: String, beifahrer: String, funk: String, bodycam: String, fahrzeug: String,
                     bfunk: String = "", bbodycam: String = "") {
        val tourIds = tour?.objekte ?: objekte.keys.sorted()
        // Dieselbe Tour wurde vor kurzem beendet (z. B. aus Versehen): fortsetzen – erledigte Stopps bleiben erledigt
        val alt = tour?.let { beendeteTour(it.id) }
        if (tour != null && alt != null) {
            val ids = fortsetzenObjekte(alt.objekte, tourIds)
            session = alt.copy(
                revier = revier, tourName = tour.name, fahrer = fahrer, beifahrer = beifahrer, funk = funk, bodycam = bodycam,
                fahrzeug = fahrzeug, bfunk = bfunk, bbodycam = bbodycam, objekte = ids, aktiverBesuch = "",
                cmds = alt.cmds + aktuelleBefehle().map { it.id }, tourStand = baseTouren.firstOrNull { it.id == tour.id }?.objekte,
            )
            prefs.edit().remove("tour_ende_${tour.id}").apply()
            persistSession()
            besuchLeeren()
            addEvent("start", text = "Kontrolle fortgesetzt")
            scheduleTermine()
            status = "Tour fortgesetzt – bereits erledigte Stopps sind übernommen"
            return
        }
        val ids = if (tour != null) gemerkteReihenfolge(tour.id, tourIds) else tourIds
        session = Session(
            UUID.randomUUID().toString(), revier, tour?.id ?: "", tour?.name ?: "Freie Kontrolle",
            fahrer, beifahrer, funk, bodycam, fahrzeug, ids, start = System.currentTimeMillis(),
            bfunk = bfunk, bbodycam = bbodycam,
            cmds = aktuelleBefehle().map { it.id }.toSet(),
            tourStand = baseTouren.firstOrNull { it.id == tour?.id }?.objekte,
        )
        // erst jetzt: der Tagesplan richtet sich nach dem Beginn DIESES Einsatzes
        session = session?.copy(
            verschluss = marksFuerTour(tour?.verschluss, tourIds, "zu"),   // Markierungen beziehen sich auf die Tour-Reihenfolge
            aufschluss = marksFuerTour(tour?.aufschluss, tourIds, "auf"),
            markiertZu = tour?.verschluss?.mapNotNull { tourIds.getOrNull(it) }?.toSet() ?: emptySet(),
        )
        persistSession()
        besuchLeeren()
        addEvent("start")
        scheduleTermine()
    }

    /** 🔒/🔓-Markierungen der Tour ("ID#n" = n-ter Besuch des Objekts). Nur DIESE Tour ver-/aufschließt dort.
     *  Objekte mit Tagesplan: Markierung nur an Tagen, an denen laut Plan ver- bzw. aufgeschlossen wird. */
    private fun marksFuerTour(idx: Set<Int>?, ids: List<String>, art: String): Set<String> =
        idx?.mapNotNull { i ->
            val oid = ids.getOrNull(i) ?: return@mapNotNull null
            val o = objekte[oid]
            if (o == null || o.plan.isEmpty() || planHeute(o).any { it.art == art }) "$oid#${ids.subList(0, i + 1).count { it == oid }}" else null
        }?.toSet() ?: emptySet()

    /** Kontrolle dieser Tour, die vor höchstens [FORTSETZEN_STUNDEN] Stunden auf diesem Handy beendet wurde – oder null. */
    fun beendeteTour(tourId: String): Session? {
        val roh = prefs.getString("tour_ende_$tourId", null) ?: return null
        return runCatching {
            val j = JSONObject(roh)
            if (System.currentTimeMillis() - j.getLong("zeit") > FORTSETZEN_STUNDEN * 3600_000L) null
            else Session.fromJson(j.getString("session")).takeIf { it.besuche.isNotEmpty() }
        }.getOrNull()
    }

    fun endEinsatz() {
        besuchLeeren()
        addEvent("ende")
        // nur merken, wenn schon ein Stopp erledigt ist – eine nur angesehene Tour soll beim nächsten Start nicht als „schon gefahren“ erscheinen
        session?.takeIf { it.tourId.isNotEmpty() && it.besuche.isNotEmpty() }?.let { s ->   // für „Tour erneut starten“ am selben Tag merken
            val e = prefs.edit()
            val grenze = System.currentTimeMillis() - FORTSETZEN_STUNDEN * 3600_000L
            prefs.all.forEach { (k, v) ->
                if (k.startsWith("tour_ende_") && runCatching { JSONObject(v as String).getLong("zeit") < grenze }.getOrDefault(true)) e.remove(k)
            }
            e.putString("tour_ende_${s.tourId}", JSONObject().put("zeit", System.currentTimeMillis()).put("session", s.toJson()).toString())
            e.apply()
        }
        val alt = session
        session = null
        persistSession()
        alt?.let { queueStatus(it, true) }
        cancelTermine()
    }

    private fun persistSession() {
        prefs.edit().apply { session?.let { putString("session", it.toJson()) } ?: remove("session") }.apply()
        session?.let { queueStatus(it, false) }
    }

    /** Live-Stand zum Hochladen vormerken (wird beim nächsten Senden in Nextcloud abgelegt). */
    private fun queueStatus(s: Session, ende: Boolean) {
        val j = JSONObject().put("einsatz", s.einsatz).put("fahrer", s.fahrer).put("beifahrer", s.beifahrer)
            .put("tour", s.tourName).put("revier", s.revier).put("fahrzeug", s.fahrzeug).put("start", s.start)
            .put("zeit", System.currentTimeMillis()).put("ende", ende).put("objekte", JSONArray(s.objekte))
            .put("besuche", JSONObject(s.besuche)).put("nicht", JSONArray(s.nicht.toList())).put("aktiv", s.aktiverBesuch)
        prefs.edit().putString("status_name", "Status/${s.start}_${s.einsatz}.json").putString("status_json", j.toString()).apply()
    }

    private fun sendeStatus(d: Dav) {
        val name = prefs.getString("status_name", null) ?: return
        val json = prefs.getString("status_json", null) ?: return
        try {
            d.put(name, json.toByteArray(), "application/json")
            prefs.edit().remove("status_name").remove("status_json").apply()
        } catch (_: Exception) {
        }
    }

    /** Touren, die gerade jemand fährt (Status ohne Ende, letzter Stand jünger als 10 Std): Tourname → Fahrer. Eigener Einsatz zählt nicht. */
    fun belegteTouren(): Map<String, String> {
        val grenze = System.currentTimeMillis() - 10 * 3600_000L
        val eigene = session?.einsatz
        return fahrerStatus.filter { !it.ende && it.zeit >= grenze && it.einsatz != eigene && it.tour.isNotBlank() }
            .associate { it.tour to it.fahrer }
    }

    /** Letzte Meldung des Fahrers auf dieser Tour ist über 2 Stunden alt – vermutlich wurde „Tour beenden“ vergessen. */
    fun tourVermutlichVergessen(tour: String): Boolean {
        val letzte = fahrerStatus.filter { !it.ende && it.tour == tour }.maxOfOrNull { it.zeit } ?: return false
        return System.currentTimeMillis() - letzte > 2 * 3600_000L
    }

    /** Admin: Stand aller Fahrer der letzten 20 Stunden laden. */
    suspend fun ladeFahrerStatus(): String? = withContext(Dispatchers.IO) {
        val d = dav() ?: return@withContext "Nextcloud nicht eingerichtet"
        try {
            val grenze = System.currentTimeMillis() - BEFEHL_GUELTIG_MS
            val l = d.listNames("Status").filter { (it.substringBefore('_').toLongOrNull() ?: 0L) >= grenze }.mapNotNull { n ->
                d.get("Status/$n")?.let { raw ->
                    runCatching {
                        val j = JSONObject(String(raw))
                        FahrerStatus(
                            j.getString("einsatz"), j.optString("fahrer"), j.optString("beifahrer"), j.optString("tour"),
                            j.optString("revier"), j.optString("fahrzeug"), j.optLong("start"), j.optLong("zeit"), j.optBoolean("ende"),
                            strList(j.optJSONArray("objekte")),
                            j.optJSONObject("besuche")?.let { b -> b.keys().asSequence().associateWith { k -> b.getInt(k) } } ?: emptyMap(),
                            strList(j.optJSONArray("nicht")).toSet(), j.optString("aktiv"),
                        )
                    }.getOrNull()
                }
            }
            fahrerStatus = l.sortedWith(compareBy({ it.ende }, { -it.zeit }))
            null
        } catch (e: Exception) {
            "Keine Verbindung"
        }
    }

    fun markVisited(oid: String) {
        val s = session ?: return
        val nowMs = System.currentTimeMillis()
        // Ein Besuch läuft, bis der Fahrer "Fertig" drückt (Sicherheitsnetz: nach 3 Std Pause zählt es neu)
        val neu = s.aktiverBesuch != oid || nowMs - (s.letzterBesuch[oid] ?: 0L) > 3 * 3600_000L
        session = s.copy(
            aktiverBesuch = oid,
            visited = s.visited + oid,
            besuche = if (neu) s.besuche + (oid to ((s.besuche[oid] ?: 0) + 1)) else s.besuche,
            letzterBesuch = s.letzterBesuch + (oid to nowMs),
        )
        persistSession()
    }

    fun beendeBesuch() {
        val s = session ?: return
        if (s.aktiverBesuch.isEmpty()) return
        // Ende des Besuchs für die Zeit-Auswertung der Leitstelle (Zeit am Objekt, Fahrtzeit) – kein Wachbuch-Eintrag
        addEvent("besuch_ende", objekt = s.aktiverBesuch)
        session = (session ?: s).copy(aktiverBesuch = "")
        persistSession()
    }

    // ------------------------------------------------------------------ Reihenfolge ändern
    fun moveObjekt(index: Int, delta: Int) {
        val s = session ?: return
        val l = s.objekte.toMutableList()
        val j = index + delta
        if (index !in l.indices || j !in l.indices) return
        java.util.Collections.swap(l, index, j)
        session = s.copy(objekte = l)
        persistSession()
        reihenfolgeMerken()
    }

    fun moveObjektTo(from: Int, to: Int) {
        val s = session ?: return
        if (from !in s.objekte.indices || to !in s.objekte.indices || from == to) return
        val l = s.objekte.toMutableList()
        l.add(to, l.removeAt(from))
        session = s.copy(objekte = l)
        persistSession()
        reihenfolgeMerken()
    }

    /** Von Hand geänderte Reihenfolge je Tour auf diesem Handy merken – beim nächsten Start derselben Tour gilt sie wieder. */
    private fun reihenfolgeMerken() {
        val s = session ?: return
        if (s.tourId.isEmpty()) return
        val e = prefs.edit()
        // alte Einträge (z. B. Tagestouren vergangener Tage) nach 14 Tagen aufräumen
        val grenze = System.currentTimeMillis() - 14L * 24 * 3600 * 1000
        prefs.all.forEach { (k, v) ->
            if (k.startsWith("reihenfolge_") && runCatching { JSONObject(v as String).optLong("zeit") < grenze }.getOrDefault(true)) e.remove(k)
        }
        e.putString("reihenfolge_${s.tourId}", JSONObject().put("zeit", System.currentTimeMillis()).put("objekte", JSONArray(s.objekte)).toString())
        e.apply()
    }

    /** Gemerkte Reihenfolge auf die (evtl. inzwischen geänderte) Tour anwenden: Objekte, die nicht mehr in der Tour sind,
     *  fallen weg; neue Objekte kommen an ihrer Stelle aus der Tour dazu (hinter den Vorgänger aus der Tour). */
    private fun gemerkteReihenfolge(tourId: String, tourIds: List<String>): List<String> {
        val roh = prefs.getString("reihenfolge_$tourId", null) ?: return tourIds
        val gemerkt = runCatching { strList(JSONObject(roh).optJSONArray("objekte")) }.getOrNull() ?: return tourIds
        return reihenfolgeAnwenden(gemerkt, tourIds)
    }

    /** Stopp bewusst nicht durchgeführt (mit Grund). Zählt als erledigt, steht aber mit Grund in der Auswertung. */
    fun nichtDurchgefuehrt(oid: String, grund: String) {
        val s = session ?: return
        val k = (s.besuche[oid] ?: 0) + 1
        addEvent("nicht_durchgefuehrt", objekt = oid, text = grund)
        val cur = session ?: return
        session = cur.copy(
            visited = cur.visited + oid,
            besuche = cur.besuche + (oid to k),
            letzterBesuch = cur.letzterBesuch + (oid to System.currentTimeMillis()),
            nicht = cur.nicht + "$oid#$k",
        )
        persistSession()
    }

    // ------------------------------------------------------------------ Alarmfahrt
    private fun alarmOid(oid: String) = oid.trim().replace("|", "-").replace("/", "-")

    private fun merkeName(oid: String, name: String) {
        val s = session ?: return
        if (name.isNotBlank() && objekte[oid] == null) {
            session = s.copy(namen = s.namen + (oid to name.trim()))
            persistSession()
        }
    }

    fun alarmAnkunft(oidIn: String, name: String, zeit: String) {
        val oid = alarmOid(oidIn)
        merkeName(oid, name)
        addEvent("alarm_ankunft", objekt = oid, text = "Alarmfahrt: am Objekt angekommen ($zeit Uhr)")
    }

    fun alarmEnde(oidIn: String, name: String, ankunft: String, vorkommnis: String, massnahme: String, wichtig: Boolean) {
        val oid = alarmOid(oidIn)
        merkeName(oid, name)
        addEvent(
            "alarmfahrt", objekt = oid, wichtig = wichtig,
            text = "Alarmfahrt – angekommen $ankunft Uhr. Vorkommnis: ${vorkommnis.trim()}. Maßnahme: ${massnahme.trim()}",
            extra = mapOf("ankunft" to ankunft, "vorkommnis" to vorkommnis.trim(), "massnahme" to massnahme.trim()),
        )
    }

    fun objektNachOben(index: Int) {
        val s = session ?: return
        if (index !in s.objekte.indices) return
        val l = s.objekte.toMutableList()
        l.add(0, l.removeAt(index))
        session = s.copy(objekte = l)
        persistSession()
    }

    // ------------------------------------------------------------------ Feste Termine
    private fun parseTermine(a: JSONArray?): List<Termin> {
        if (a == null) return emptyList()
        val names = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
        return (0 until a.length()).mapNotNull { i ->
            val t = a.optJSONObject(i) ?: return@mapNotNull null
            val z = t.optString("zeit")
            if (!Regex("\\d{1,2}:\\d{2}").matches(z)) return@mapNotNull null
            Termin(z.padStart(5, '0'), strList(t.optJSONArray("tage")).mapNotNull { n -> names.indexOf(n).takeIf { it >= 0 }?.plus(1) })
        }
    }

    private fun parseFenster(a: JSONArray?): List<Fenster> {
        if (a == null) return emptyList()
        val names = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
        val rx = Regex("\\d{1,2}:\\d{2}")
        return (0 until a.length()).mapNotNull { i ->
            val t = a.optJSONObject(i) ?: return@mapNotNull null
            val v = t.optString("von"); val b = t.optString("bis")
            if (!rx.matches(v) || !rx.matches(b)) return@mapNotNull null
            Fenster(v.padStart(5, '0'), b.padStart(5, '0'),
                strList(t.optJSONArray("tage")).mapNotNull { n -> names.indexOf(n).takeIf { it >= 0 }?.plus(1) })
        }
    }

    private fun parsePlan(a: JSONArray?): List<PlanEintrag> {
        if (a == null) return emptyList()
        val names = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
        fun uhr(z: String) = if (Regex("\\d{1,2}:\\d{2}").matches(z)) z.padStart(5, '0') else ""
        return (0 until a.length()).mapNotNull { i ->
            val v = a.optJSONObject(i) ?: return@mapNotNull null
            val art = v.optString("art", "zu").ifBlank { "zu" }
            PlanEintrag(
                nr = i, art = art, anzahl = v.optInt("anzahl", 1).coerceAtLeast(1), max = v.optInt("max", 0),
                proWoche = v.optString("je") == "Woche",
                tage = strList(v.optJSONArray("tage")).mapNotNull { n -> names.indexOf(n).takeIf { it >= 0 }?.plus(1) },
                datum = v.optString("datum").takeIf { Regex("\\d{4}-\\d{2}-\\d{2}").matches(it) } ?: "",
                zeit = uhr(v.optString("zeit")), bis = uhr(v.optString("bis")), saison = v.optString("saison"),
                monate = v.optJSONArray("monate")?.let { m -> (0 until m.length()).map { m.optInt(it) } } ?: emptyList(),
                text = v.optString("text"),
            )
        }
    }

    private fun einsatzBeginn(): LocalDateTime {
        val s = session
        return if (s != null && s.start > 0) LocalDateTime.ofInstant(java.time.Instant.ofEpochMilli(s.start), ZoneId.systemDefault())
        else LocalDateTime.now()
    }

    /** Tag der Schicht: Touren, die nach Mitternacht (bis 6 Uhr) beginnen, zählen zum Vortag. */
    fun einsatzTag(): LocalDate {
        val t = einsatzBeginn()
        return if (t.hour < 6) t.toLocalDate().minusDays(1) else t.toLocalDate()
    }

    /** Für welchen Kalendertag gilt der Eintrag in dieser Schicht? Morgens fällige Aufträge (Aufschließen)
     *  gehören bei einer Nachtschicht zum nächsten Morgen, alle anderen zum Tag des Schichtbeginns. */
    private fun tagFuer(e: PlanEintrag): LocalDate {
        if (!e.morgens) return einsatzTag()
        val t = einsatzBeginn()
        return if (t.hour >= 12) t.toLocalDate().plusDays(1) else t.toLocalDate()
    }

    /** Was laut Tagesplan in dieser Schicht beim Objekt zu tun ist. */
    fun planHeute(o: Objekt?): List<PlanEintrag> = o?.plan?.filter { it.gilt(tagFuer(it)) } ?: emptyList()

    /** Verschließen ("zu") / Aufschließen ("auf") für DIESE Tour am Objekt. */
    data class Auftrag(val art: String, val titel: String, val text: String, val erledigt: Boolean, val hier: Boolean)

    /** Ist das Objekt in dieser Tour (bis zum Besuch Nr. besuchNr) für "zu"/"auf" markiert? */
    private fun markiertBis(oid: String, art: String, besuchNr: Int): Boolean {
        val s = session ?: return false
        val marks = if (art == "auf") s.aufschluss else s.verschluss
        return marks.any { it.substringBeforeLast("#") == oid && (it.substringAfterLast("#").toIntOrNull() ?: 1) <= besuchNr }
    }

    fun auftragErledigt(oid: String, art: String): Boolean = session?.auftraege?.contains("$oid|$art") == true

    /** Aufträge dieser Tour am Objekt: nur wo die Tour 🔒/🔓 markiert hat – und (mit Tagesplan) nur an dessen Tagen.
     *  Erscheint ab dem markierten Besuch, bis es eingetragen ist. Andere Touren sehen nur die Kontrolle. */
    fun auftraege(o: Objekt?, oid: String, besuchNr: Int): List<Auftrag> {
        val heute = planHeute(o)
        return listOf("zu", "auf").mapNotNull { art ->
            if (!markiertBis(oid, art, besuchNr)) return@mapNotNull null
            val e = heute.firstOrNull { it.art == art }
            if (o != null && o.plan.isNotEmpty() && e == null) return@mapNotNull null  // laut Tagesplan heute nicht
            val marks = if (art == "auf") session?.aufschluss else session?.verschluss
            Auftrag(art, e?.titel ?: (if (art == "auf") "🔓 Aufschließen" else "🔒 Verschließen"), e?.text ?: "",
                auftragErledigt(oid, art), marks?.contains("$oid#$besuchNr") == true)
        }
    }

    /** Verschließen/Aufschließen erledigt: Ereignis fürs Wachbuch und Haken in der Tour. */
    fun auftragEintragen(oid: String, a: Auftrag) {
        val s = session ?: return
        val was = if (a.art == "auf") "Objekt aufgeschlossen" else "Objekt verschlossen"
        addEvent("kontrolle", objekt = oid, text = was + if (a.text.isNotEmpty()) " (${a.text})" else "")
        markVisited(oid)
        session = (session ?: s).copy(auftraege = (session ?: s).auftraege + "$oid|${a.art}")
        persistSession()
    }

    /** Ist die Kontrolle (Stopp Nr. nr) des Objekts abgeschlossen? Dann nur noch ansehen + Nachtrag. */
    fun besuchAbgeschlossen(oid: String, nr: Int): Boolean {
        val s = session ?: return false
        val n = s.besuche[oid] ?: 0
        return n >= nr && !(s.aktiverBesuch == oid && n == nr)
    }

    /** Einträge einer Kontrolle: (Uhrzeit, Text). */
    fun protokoll(oid: String, nr: Int): List<Pair<String, String>> =
        session?.protokoll?.filter { it.substringBefore("\t") == "$oid#$nr" }
            ?.map { it.substringAfter("\t").substringBefore("\t") to it.substringAfter("\t").substringAfter("\t") }
            ?: emptyList()

    /** Nachtrag zu einer abgeschlossenen Kontrolle – zählt nicht als neuer Besuch. */
    fun nachtragEintragen(oid: String, nr: Int, text: String, wichtig: Boolean) {
        addEvent("vorkommnis", objekt = oid, text = text.trim(), wichtig = wichtig, kategorie = "Nachtrag",
            besuchNr = nr, extra = mapOf("nachtrag" to "1"))
    }

    /** Kontrollen laut Tagesplan in dieser Schicht (min, max) – für alle Touren zusammen; (0, 0) = keine Vorgabe. */
    fun kontrollenHeute(o: Objekt?): Pair<Int, Int> {
        val k = planHeute(o).filter { it.art == "K" && !it.proWoche }
        return k.sumOf { it.anzahl } to k.sumOf { maxOf(it.max, it.anzahl) }
    }

    /** Diese Tour verschließt hier sonst, laut Tagesplan aber heute nicht → „heute NICHT verschließen“. */
    fun heuteNichtVerschliessen(o: Objekt?, oid: String): Boolean =
        o != null && o.plan.any { it.art == "zu" } && planHeute(o).none { it.art == "zu" } &&
            (session?.let { s -> s.markiertZu.contains(oid) } == true)

    /** Kurzer Text für die Stopp-Liste, z. B. "🔒 Verschließen ✓ · 👁 3× Kontrolle". */
    fun planKurz(o: Objekt?, oid: String, besuchNr: Int): String {
        if (o == null || o.plan.isEmpty()) return ""
        val h = planHeute(o)
        val teile = mutableListOf<String>()
        auftraege(o, oid, besuchNr).forEach { a -> teile.add(a.titel.substringBefore(" – ") + if (a.erledigt) " ✓" else "") }
        h.filter { it.art == "W" }.forEach { teile.add(it.titel.substringBefore(" – ")) }
        val (k, kMax) = kontrollenHeute(o)
        if (k > 0) teile.add("👁 " + (if (kMax > k) "$k–$kMax" else "$k") + "× Kontrolle")
        h.filter { it.art == "K" && it.proWoche }.forEach { teile.add("👁 ${it.anzahl}" + (if (it.max > it.anzahl) "–${it.max}" else "") + "× pro Woche") }
        if (heuteNichtVerschliessen(o, oid)) teile.add("heute NICHT verschließen")
        return if (teile.isEmpty()) "heute nur Kontrolle" else teile.joinToString(" · ")
    }

    /** Feste Zeiten (z. B. Verschließen 22:00) gelten nur in der Tour, die das Objekt mit 🔒 verschließt.
     *  Verschließt keine heutige Tour das Objekt, gelten sie wie bisher in jeder Tour, die es enthält. */
    private fun termineGelten(oid: String): Boolean {
        if (session?.markiertZu?.contains(oid) == true) return true
        return tourenJetzt().none { t -> t.verschluss.any { i -> t.objekte.getOrNull(i) == oid } }
    }

    private fun occurrences(oid: String, base: LocalDate): List<Pair<String, LocalDateTime>> {
        val o = objekte[oid] ?: return emptyList()
        val out = mutableListOf<Pair<String, LocalDateTime>>()
        val keys = mutableSetOf<String>()
        fun add(d: LocalDate, zeit: String) {
            val key = "$oid|$d|$zeit"
            if (keys.add(key)) out.add(key to d.atTime(zeit.substringBefore(":").toInt(), zeit.substringAfter(":").toInt()))
        }
        for (off in -1L..1L) {
            val d = base.plusDays(off)
            if (termineGelten(oid)) for (t in o.termine) {
                if (t.tage.isNotEmpty() && d.dayOfWeek.value !in t.tage) continue
                add(d, t.zeit)
            }
            // Tagesplan-Aufträge mit Uhrzeit zählen wie feste Termine (Erinnerung, Pünktlichkeit, „verpasst“)
            // Ver-/Aufschließen nur für die Tour, die es laut 🔒/🔓 erledigt
            val s = session
            for (e in o.plan) {
                val zaehlt = when (e.art) {
                    "K" -> e.bis.isEmpty()   // „22:00–06:00“ ist ein Zeitfenster, kein fester Termin um 22:00
                    "zu" -> s?.markiertZu?.contains(oid) == true
                    "auf" -> s?.aufschluss?.any { it.substringBeforeLast("#") == oid } == true
                    else -> false
                }
                if (e.zeit.isNotEmpty() && zaehlt && e.gilt(d)) add(d, e.zeit)
            }
        }
        return out
    }

    private fun minutesBetween(a: LocalDateTime, b: LocalDateTime): Long = java.time.Duration.between(a, b).toMinutes()

    /** Feste Termine, die jetzt angezeigt werden sollen (Vorwarnung bis 60 Min nach der Karenzzeit). */
    fun anstehend(now: LocalDateTime): List<Anstehend> {
        val s = session ?: return emptyList()
        val out = mutableListOf<Anstehend>()
        for (oid in s.objekte.distinct()) {
            for ((key, at) in occurrences(oid, now.toLocalDate())) {
                if (key in s.erledigt || key in s.verpasst) continue
                val untilMin = minutesBetween(now, at)  // >0: noch Zeit, <0: schon vorbei
                if (untilMin > vorwarnungMin || untilMin < -(karenzMin + 60)) continue
                val state = if (untilMin > karenzMin) 0 else if (untilMin >= -karenzMin) 1 else 2
                out.add(Anstehend(key, oid, key.substringAfterLast("|"), untilMin, state))
            }
        }
        return out.sortedBy { it.minuten }
    }

    /** Ordnet einen Besuch dem nächsten offenen Termin zu: (Uhrzeit, Abweichung in Min, Status) oder null. */
    private fun matchTermin(oid: String): Triple<String, Long, String>? {
        val s = session ?: return null
        val now = LocalDateTime.now()
        val best = occurrences(oid, now.toLocalDate())
            .filter { (key, at) ->
                key !in s.erledigt && minutesBetween(now, at) <= vorwarnungMin && minutesBetween(now, at) >= -(karenzMin + 60)
            }
            .minByOrNull { (_, at) -> Math.abs(minutesBetween(now, at)) } ?: return null
        val diff = minutesBetween(best.second, now)  // >0: später als der Termin
        val status = if (Math.abs(diff) <= karenzMin) "pünktlich" else if (diff < 0) "zu früh" else "zu spät"
        session = s.copy(erledigt = s.erledigt + best.first)
        persistSession()
        terminHinweisEntfernen(best.first)
        return Triple(best.first.substringAfterLast("|"), diff, status)
    }

    /** Meldet Termine, die nicht angefahren wurden (läuft regelmäßig, solange die App offen ist). */
    fun checkVerpasst(now: LocalDateTime) {
        val s = session ?: return
        val startAt = if (s.start > 0) LocalDateTime.ofInstant(java.time.Instant.ofEpochMilli(s.start), ZoneId.systemDefault()) else null
        val neu = mutableListOf<Pair<String, String>>()
        for (oid in s.objekte.distinct()) {
            for ((key, at) in occurrences(oid, now.toLocalDate())) {
                if (key in s.erledigt || key in s.verpasst) continue
                if (startAt != null && at.isBefore(startAt.minusMinutes(vorwarnungMin.toLong()))) continue
                if (minutesBetween(at, now) > karenzMin + 60) neu.add(key to oid)
            }
        }
        if (neu.isEmpty()) return
        session = s.copy(verpasst = s.verpasst + neu.map { it.first })
        persistSession()
        for ((key, oid) in neu) {
            terminHinweisEntfernen(key)
            addEvent("termin_verpasst", objekt = oid, text = "Fester Termin ${key.substringAfterLast("|")} Uhr nicht angefahren")
        }
    }

    /** Benachrichtigungen (auch bei geschlossener App) für die kommenden festen Termine einplanen. */
    fun scheduleTermine() {
        val s = session ?: return
        cancelTermine()
        val am = ctx.getSystemService(Context.ALARM_SERVICE) as android.app.AlarmManager
        val now = LocalDateTime.now()
        val codes = mutableSetOf<String>()
        for (oid in s.objekte.distinct()) {
            for ((key, at) in occurrences(oid, now.toLocalDate())) {
                if (key in s.erledigt || key in s.verpasst) continue
                val warn = at.minusMinutes(vorwarnungMin.toLong())
                if (!warn.isAfter(now)) continue
                val name = objekte[oid]?.name ?: s.namen[oid] ?: ""
                val code = key.hashCode()
                val intent = android.content.Intent(ctx, TerminReceiver::class.java)
                    .putExtra("code", code)
                    .putExtra("text", "Objekt $oid $name gleich anfahren – fällig um ${key.substringAfterLast("|")} Uhr")
                val pi = android.app.PendingIntent.getBroadcast(
                    ctx, code, intent, android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_UPDATE_CURRENT,
                )
                val millis = warn.atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
                try {
                    am.setAndAllowWhileIdle(android.app.AlarmManager.RTC_WAKEUP, millis, pi)
                    codes.add(code.toString())
                } catch (_: Exception) {
                }
            }
        }
        prefs.edit().putStringSet("alarm_codes", codes).apply()
    }

    /** Nimmt die Statusleisten-Meldung „gleich anfahren“ weg (und den noch offenen Alarm), sobald der Termin erledigt ist. */
    private fun terminHinweisEntfernen(key: String) {
        val code = key.hashCode()
        try {
            androidx.core.app.NotificationManagerCompat.from(ctx).cancel(code)
            val am = ctx.getSystemService(Context.ALARM_SERVICE) as android.app.AlarmManager
            val pi = android.app.PendingIntent.getBroadcast(
                ctx, code, android.content.Intent(ctx, TerminReceiver::class.java),
                android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_NO_CREATE,
            )
            if (pi != null) am.cancel(pi)
        } catch (e: Exception) {
            android.util.Log.w("Termin", "Hinweis entfernen fehlgeschlagen", e)
        }
    }

    fun cancelTermine() {
        val am = ctx.getSystemService(Context.ALARM_SERVICE) as android.app.AlarmManager
        for (c in prefs.getStringSet("alarm_codes", emptySet()) ?: emptySet()) {
            val code = c.toIntOrNull() ?: continue
            val pi = android.app.PendingIntent.getBroadcast(
                ctx, code, android.content.Intent(ctx, TerminReceiver::class.java),
                android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_NO_CREATE,
            )
            if (pi != null) am.cancel(pi)
        }
        prefs.edit().remove("alarm_codes").apply()
    }

    private fun hmac(key: ByteArray, data: ByteArray): ByteArray {
        val m = Mac.getInstance("HmacSHA256")
        m.init(SecretKeySpec(key, "HmacSHA256"))
        return m.doFinal(data)
    }

    /** Entschlüsselt einen QR-Inhalt (Objekt-ID, Kontrollpunkt-ID, Standort); null bei fremdem/ungültigem Code. */
    fun qrDecode(token: String): List<String>? {
        try {
            if (qrKey.isBlank()) return null
            val key = android.util.Base64.decode(qrKey, android.util.Base64.DEFAULT)
            val raw = android.util.Base64.decode(
                token.trim(), android.util.Base64.URL_SAFE or android.util.Base64.NO_PADDING or android.util.Base64.NO_WRAP,
            )
            if (raw.size < 18) return null
            val nonce = raw.copyOfRange(0, 9)
            val ct = raw.copyOfRange(9, raw.size - 8)
            val tag = raw.copyOfRange(raw.size - 8, raw.size)
            val kEnc = hmac(key, "enc".toByteArray())
            val kMac = hmac(key, "mac".toByteArray())
            val exp = hmac(kMac, nonce + ct).copyOf(8)
            if (!java.security.MessageDigest.isEqual(tag, exp)) return null
            val plain = ByteArray(ct.size)
            var ks = ByteArray(0)
            for (n in ct.indices) {
                if (n % 32 == 0) {
                    val c = n / 32
                    val ctr = nonce + byteArrayOf((c ushr 24).toByte(), (c ushr 16).toByte(), (c ushr 8).toByte(), c.toByte())
                    ks = hmac(kEnc, ctr)
                }
                plain[n] = (ct[n].toInt() xor ks[n % 32].toInt()).toByte()
            }
            val p = String(plain, Charsets.UTF_8).split("\u001f")
            return if (p.size == 3) p else null
        } catch (_: Exception) {
            return null
        }
    }

    /** Verarbeitet einen gescannten (verschlüsselten) Kontrollpunkt-QR-Code. */
    fun handleScan(text: String): Pair<String?, String> {
        if (qrKey.isBlank()) return null to "Konfiguration fehlt – bitte zuerst 'Aktualisieren' (Internet nötig)"
        val p = qrDecode(text) ?: return null to "Kein gültiger Kontrollpunkt-Code"
        addEvent("kontrollpunkt", objekt = p[0], kp = p[1], kpStandort = p[2])
        markVisited(p[0])
        return p[0] to "Kontrollpunkt ${p[1]} erfasst"
    }

    // ------------------------------------------------------------------ Ereignisse + Upload
    private fun outbox() = File(ctx.filesDir, "outbox").also { it.mkdirs() }

    fun countPending(): Int = outbox().listFiles { f -> f.extension == "json" }?.size ?: 0

    /** Einträge des laufenden Einsatzes je Besuch (Kopie, auch nach dem Senden) – zum nachträglichen Ändern. */
    private fun besuchDir() = File(ctx.filesDir, "besuch").also { it.mkdirs() }

    private fun besuchLeeren() { besuchDir().listFiles()?.forEach { it.delete() } }

    /** Einträge dieses Besuchs (älteste zuerst), ersetzte (geänderte) Fassungen ausgeblendet. */
    fun besuchEintraege(oid: String, nr: Int): List<JSONObject> {
        val alle = besuchDir().listFiles { f -> f.extension == "json" }?.mapNotNull { f ->
            runCatching { JSONObject(f.readText()) }.getOrNull()
        }?.filter { it.optString("objekt") == oid && it.optInt("besuch", -1) == nr } ?: emptyList()
        val ersetzt = alle.mapNotNull { it.optString("ersetzt").ifBlank { null } }.toSet()
        return alle.filter { it.optString("id") !in ersetzt }.sortedBy { it.optString("zeit") + it.optString("id") }
    }

    /** Zeile für die Anzeige/das Protokoll eines Besuchs. */
    fun zeileVon(j: JSONObject): String {
        val kat = j.optString("kategorie"); val text = j.optString("text")
        val n = j.optJSONArray("fotos")?.length() ?: 0
        return (if (j.optBoolean("wichtig")) "❗ " else "") + when {
            j.optString("typ") == "kontrollpunkt" -> "Kontrollpunkt " + j.optString("kp").ifBlank { text }
            kat.isNotBlank() && text.isNotBlank() -> "$kat: $text"
            else -> kat.ifBlank { text }
        } + (if (n > 0) "  [$n Foto(s)]" else "")
    }

    /** Eintrag dieses Besuchs nachträglich ändern (solange das Objekt nicht abgeschlossen ist). Noch nicht gesendet:
     *  wird einfach überschrieben. Schon gesendet: neue Fassung mit „ersetzt“ – die Leitstelle zeigt nur noch diese. */
    suspend fun eintragAendern(alt: JSONObject, kategorie: String, arten: List<String>, eingabe: String, wichtig: Boolean, person: String) {
        val s = session ?: return
        val altId = alt.optString("id")
        val personPflicht = arten.any { istPersonKategorie(it) }
        val text = if (personPflicht) "Name: ${person.trim()}" + (if (eingabe.isNotBlank()) " – ${eingabe.trim()}" else "") else eingabe.trim()
        val j = JSONObject(alt.toString()).put("kategorie", kategorie).put("text", text).put("wichtig", wichtig)
            .put("eingabe", eingabe.trim()).put("arten", arten.joinToString("|"))
        if (personPflicht) j.put("person", person.trim()) else j.remove("person")
        val altZeile = zeileVon(alt)
        val out = outbox()
        val imAusgang = File(out, "$altId.json")
        val neuId: String = mutex.withLock {   // gleiche Sperre wie flush(): eine Datei wird nie gleichzeitig gesendet und geändert
            if (imAusgang.exists()) {
                imAusgang.writeText(j.toString())
                altId
            } else {
                val now = OffsetDateTime.now()
                val nid = now.format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")) + "_" + UUID.randomUUID().toString().take(8)
                j.put("id", nid).put("ersetzt", altId)
                    .put("geaendert", now.format(DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ssXXX")))
                File(out, "$nid.json").writeText(j.toString())
                nid
            }
        }
        if (neuId != altId) File(besuchDir(), "$altId.json").delete()
        File(besuchDir(), "$neuId.json").writeText(j.toString())
        val key = "${alt.optString("objekt")}#${alt.optInt("besuch")}"
        val neueZeile = zeileVon(j)
        var ersetzt = false
        session = s.copy(protokoll = s.protokoll.map { l ->
            if (!ersetzt && l.substringBefore("\t") == key && l.substringAfter("\t").substringAfter("\t") == altZeile) {
                ersetzt = true; l.substringBeforeLast(altZeile) + neueZeile
            } else l
        })
        persistSession()
        merkeText(eingabe)
        pending = countPending()
        scope.launch { flush() }
        scheduleFlush()
    }

    fun addEvent(
        typ: String, objekt: String = "", text: String = "", wichtig: Boolean = false,
        kp: String = "", kpStandort: String = "", photos: List<File> = emptyList(), kategorie: String = "",
        extra: Map<String, String> = emptyMap(),
        besuchNr: Int? = null,  // nur für Nachträge zu einer abgeschlossenen Kontrolle
    ): String {
        val s = session
        val tm = if (besuchNr == null && objekt.isNotEmpty() && typ in listOf("vorkommnis", "kontrolle", "kontrollpunkt")) matchTermin(objekt) else null
        val now = OffsetDateTime.now()
        val base = now.format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss")) + "_" + UUID.randomUUID().toString().take(8)
        val out = outbox()
        val names = JSONArray()
        photos.forEachIndexed { i, f ->
            val n = "${base}_${i + 1}.jpg"
            processPhoto(f, File(out, n))
            f.delete()
            names.put(n)
        }
        val j = JSONObject()
            .put("id", base).put("einsatz", s?.einsatz ?: "").put("typ", typ).put("revier", s?.revier ?: revier)
            .put("zeit", now.format(DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ssXXX")))
            .put("objekt", objekt).put("objektName", objekte[objekt]?.name ?: s?.namen?.get(objekt) ?: "").put("text", text).put("wichtig", wichtig)
            .put("kp", kp).put("kpStandort", kpStandort).put("fotos", names).put("kategorie", kategorie)
        extra.forEach { (k, v) -> j.put(k, v) }
        if (s != null && objekt.isNotEmpty() && typ in listOf("vorkommnis", "kontrolle", "kontrollpunkt", "nicht_durchgefuehrt", "besuch_ende")) {
            // wievielter Besuch dieses Objekts
            val nr = besuchNr ?: ((s.besuche[objekt] ?: 0) + (if (s.aktiverBesuch == objekt) 0 else 1))
            j.put("besuch", nr)
            if (typ != "nicht_durchgefuehrt" && typ != "besuch_ende") {
                val zeile = (if (wichtig) "❗ " else "") + when {
                    typ == "kontrollpunkt" -> "Kontrollpunkt " + kp.ifBlank { text }
                    kategorie.isNotBlank() && text.isNotBlank() -> "$kategorie: $text"
                    else -> kategorie.ifBlank { text }
                } + (if (photos.isNotEmpty()) "  [${photos.size} Foto(s)]" else "")
                val cur = session ?: s
                session = cur.copy(protokoll = cur.protokoll + "$objekt#$nr\t${now.format(DateTimeFormatter.ofPattern("HH:mm"))}\t$zeile")
                persistSession()
            }
        }
        if (tm != null) j.put("termin", tm.first).put("abweichungMin", tm.second).put("terminStatus", tm.third)
        if (typ == "start" && s != null) {
            j.put("fahrer", s.fahrer).put("beifahrer", s.beifahrer).put("funk", s.funk)
                .put("bodycam", s.bodycam).put("bfunk", s.bfunk).put("bbodycam", s.bbodycam).put("fahrzeug", s.fahrzeug).put("tour", s.tourName).put("geplant", JSONArray(s.objekte))
        }
        Loc.last?.let { j.put("lat", it.latitude).put("lon", it.longitude) }
        File(out, "$base.json").writeText(j.toString())
        if (j.has("besuch") && typ != "nicht_durchgefuehrt" && typ != "besuch_ende") File(besuchDir(), "$base.json").writeText(j.toString())
        pending = countPending()
        scope.launch { flush() }
        scheduleFlush()
        return base
    }

    /** Hintergrund-Senden: läuft auch, wenn die App geschlossen ist, sobald Internet vorhanden ist. */
    fun scheduleFlush() {
        try {
            val req = OneTimeWorkRequestBuilder<FlushWorker>()
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(ctx).enqueueUniqueWork("flush", ExistingWorkPolicy.KEEP, req)
        } catch (_: Exception) {
        }
    }

    fun hasConfig(): Boolean = url.isNotBlank() && user.isNotBlank() && pass.isNotBlank()

    /** Sendet alle gespeicherten Ereignisse (Fotos zuerst). Bei fehlender Verbindung bleibt alles in der Warteschlange. */
    suspend fun flush() {
        mutex.withLock {
            withContext(Dispatchers.IO) {
                val d = dav()
                if (d == null) {
                    status = "Nextcloud nicht eingerichtet"
                    return@withContext
                }
                if (hvOutbox().listFiles()?.isNotEmpty() == true) {
                    try { hvSenden(d) } catch (_: Exception) { }  // Hausverbote: Fehler hier hält die Ereignisse nicht auf
                }
                val out = outbox()
                val jsons = out.listFiles { f -> f.extension == "json" }?.sortedBy { it.name } ?: emptyList()
                var ok = true
                for (jf in jsons) {
                    try {
                        val j = JSONObject(jf.readText())
                        val rev = j.getString("revier")
                        val fotos = strList(j.optJSONArray("fotos"))
                        for (n in fotos) {
                            val pf = File(out, n)
                            if (pf.exists()) d.put("Fotos/$rev/$n", pf.readBytes(), "image/jpeg")
                        }
                        d.put("Ereignisse/$rev/${jf.name}", jf.readBytes(), "application/json")
                        if (wichtigSofort && j.optBoolean("wichtig") && benachrichtigen.isNotEmpty()) notify(d, "Ereignisse/$rev/${jf.name}", j)
                        fotos.forEach { File(out, it).delete() }
                        jf.delete()
                    } catch (e: Exception) {
                        ok = false
                        break
                    }
                }
                if (ok) sendeStatus(d)
                pending = countPending()
                if (jsons.isNotEmpty() || status.startsWith("Offline")) {
                    status = if (ok) "Verbunden – alles gesendet" else "Offline – wird nachgesendet"
                }
            }
        }
    }

    /** Nextcloud-Benachrichtigung an die Leitstelle (Erwähnung in einem Kommentar). Ein Fehler hier blockiert nichts. */
    private fun notify(d: Dav, rel: String, j: JSONObject) {
        try {
            val id = d.fileId(rel) ?: return
            val ment = benachrichtigen.joinToString(" ") { "@\"$it\"" }
            val txt = listOf(j.optString("kategorie"), j.optString("text")).filter { it.isNotBlank() }.joinToString(": ")
            d.comment(id, "$ment WICHTIG – Revier ${j.optString("revier")}, Objekt ${j.optString("objekt")}: $txt".take(900))
        } catch (_: Exception) {
        }
    }

    /** Fahrer fügt selbständig ein Objekt zur laufenden Kontrolle hinzu (Alarmfahrt, Übernahme von Kollegen …). */
    fun addObjekt(oidIn: String, grund: String, name: String = "") {
        val s = session ?: return
        val oid = oidIn.trim().replace("|", "-").replace("/", "-")
        if (oid.isEmpty()) return
        val schonDa = s.objekte.count { it == oid }
        // Jedes Hinzufügen ist ein weiterer Stopp (z. B. zweimal extra anfahren) – auch wenn das Objekt schon in der Tour ist
        session = s.copy(
            objekte = s.objekte + oid,
            namen = if (name.isNotBlank()) s.namen + (oid to name.trim()) else s.namen,
        )
        session?.let { cur ->
            val nowT = LocalDateTime.now()
            val past = occurrences(oid, nowT.toLocalDate()).filter { (_, at) -> minutesBetween(at, nowT) > karenzMin + 60 }.map { it.first }
            session = cur.copy(verpasst = cur.verpasst + past)
        }
        persistSession()
        scheduleTermine()
        addEvent("objekt_hinzu", objekt = oid, text = "Objekt hinzugefügt: $grund" + (if (objekte[oid] == null) " (neue ID)" else "") +
            (if (schonDa > 0) " (${schonDa + 1}. Stopp)" else ""))
    }

    internal fun processPhoto(src: File, dst: File) {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(src.path, o)
        var sample = 1
        while (max(o.outWidth, o.outHeight) / sample > 2400) sample *= 2
        val bm = BitmapFactory.decodeFile(src.path, BitmapFactory.Options().apply { inSampleSize = sample })
        if (bm == null) {
            src.copyTo(dst, overwrite = true)
            return
        }
        val rot = when (ExifInterface(src.path).getAttributeInt(ExifInterface.TAG_ORIENTATION, 1)) {
            6 -> 90f
            3 -> 180f
            8 -> 270f
            else -> 0f
        }
        val outBm = if (rot != 0f) {
            Bitmap.createBitmap(bm, 0, 0, bm.width, bm.height, Matrix().apply { postRotate(rot) }, true)
        } else bm
        dst.outputStream().use { outBm.compress(Bitmap.CompressFormat.JPEG, 82, it) }
    }
}

/** Gemerkte Reihenfolge [gemerkt] auf die aktuelle Tour [tour] anwenden (Mehrfach-Stopps zählen einzeln): Stopps, die es in
 *  der Tour nicht mehr gibt, fallen weg; neue Stopps der Tour werden hinter ihren Vorgänger aus der Tour eingefügt. */
fun reihenfolgeAnwenden(gemerkt: List<String>, tour: List<String>): List<String> {
    val rest = tour.groupingBy { it }.eachCount().toMutableMap()
    val out = mutableListOf<String>()
    for (oid in gemerkt) {
        val n = rest[oid] ?: 0
        if (n > 0) { out.add(oid); rest[oid] = n - 1 }
    }
    // neue Stopps: in Tour-Reihenfolge hinter den Vorgänger (bzw. an den Anfang)
    val schonDa = out.groupingBy { it }.eachCount().toMutableMap()
    for ((i, oid) in tour.withIndex()) {
        val vorkommen = tour.subList(0, i + 1).count { it == oid }
        if (vorkommen <= (schonDa[oid] ?: 0)) continue
        val vor = if (i == 0) -1 else out.lastIndexOf(tour[i - 1])
        out.add(vor + 1, oid)
        schonDa[oid] = (schonDa[oid] ?: 0) + 1
    }
    return out
}

/** So lange nach „Kontrolle beenden“ setzt ein erneuter Start derselben Tour die Kontrolle fort (erledigte Stopps bleiben). */
const val FORTSETZEN_STUNDEN = 12L

/** Stopps einer fortgesetzten Kontrolle: alle bisherigen (auch selbst hinzugefügte, in eigener Reihenfolge) und neue der Tour. */
fun fortsetzenObjekte(alt: List<String>, tour: List<String>): List<String> {
    val extra = alt.toMutableList()
    for (o in tour) extra.remove(o)
    return reihenfolgeAnwenden(alt, tour + extra)
}

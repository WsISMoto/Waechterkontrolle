package de.waechterkontrolle.streife

import android.Manifest
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.withStyle
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Switch
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.zIndex
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.horizontalScroll
import androidx.compose.ui.layout.ContentScale
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.Checkbox
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File
import java.util.UUID

/** Auswahl beim Fahrzeug, wenn ohne Fahrzeug kontrolliert wird. */
const val OHNE_PKW = "Kein PKW (zu Fuß)"

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        App.init(applicationContext)
        setContent {
            MaterialTheme(colorScheme = AppFarben) { Root() }
        }
    }
}

/** Dunkles Blau-Design (nachtfreundlich, keine violetten Buttons). */
val AppFarben = darkColorScheme(
    primary = Color(0xFF3F74C6), onPrimary = Color.White,
    primaryContainer = Color(0xFF1E3A63), onPrimaryContainer = Color(0xFFDCE8FA),
    secondary = Color(0xFF5B86C4), onSecondary = Color.White,
    secondaryContainer = Color(0xFF223A5C), onSecondaryContainer = Color(0xFFDCE8FA),
    tertiary = Color(0xFFF2B705), onTertiary = Color(0xFF1A1400),
    background = Color(0xFF0E1A2B), onBackground = Color(0xFFE3EAF3),
    surface = Color(0xFF14233A), onSurface = Color(0xFFE3EAF3),
    surfaceVariant = Color(0xFF1E3350), onSurfaceVariant = Color(0xFFB9C7DA),
    surfaceContainer = Color(0xFF182B45), surfaceContainerHigh = Color(0xFF1B3050),
    surfaceContainerHighest = Color(0xFF1E3350), surfaceContainerLow = Color(0xFF122036),
    surfaceContainerLowest = Color(0xFF0B1625),
    outline = Color(0xFF6C87AB), outlineVariant = Color(0xFF34506F),
    error = Color(0xFFFF8A80), onError = Color(0xFF3B0A06),
)

fun sha256Hex(s: String): String =
    java.security.MessageDigest.getInstance("SHA-256").digest(s.toByteArray()).joinToString("") { "%02x".format(it) }

fun android.content.Context.findActivity(): android.app.Activity? {
    var c: android.content.Context = this
    while (c is android.content.ContextWrapper) {
        if (c is android.app.Activity) return c
        c = c.baseContext
    }
    return null
}

sealed class Screen {
    object Settings : Screen()
    object Start : Screen()
    object Tour : Screen()
    object Alarm : Screen()
    object Admin : Screen()
    data class Obj(val id: String) : Screen()
    /** Abgeschlossene Kontrolle ansehen (nur lesen + Nachtrag). */
    data class Ansicht(val id: String, val nr: Int) : Screen()
}

@Composable
fun Root() {
    val ctx = LocalContext.current
    var screen by remember {
        mutableStateOf<Screen>(
            if (App.url.isBlank()) Screen.Settings else if (App.session != null) Screen.Tour else Screen.Start
        )
    }
    val perms = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { Loc.start(ctx) }
    LaunchedEffect(Unit) {
        val need = (listOf(Manifest.permission.CAMERA, Manifest.permission.ACCESS_FINE_LOCATION) +
            (if (android.os.Build.VERSION.SDK_INT >= 33) listOf(Manifest.permission.POST_NOTIFICATIONS) else emptyList()))
            .filter { ContextCompat.checkSelfPermission(ctx, it) != PackageManager.PERMISSION_GRANTED }
        if (need.isEmpty()) Loc.start(ctx) else perms.launch(need.toTypedArray())
    }
    LaunchedEffect(Unit) {
        // Feste Termine: Benachrichtigungen einplanen und verpasste Termine melden, solange eine Kontrolle läuft
        while (true) {
            if (App.session != null) {
                App.checkVerpasst(java.time.LocalDateTime.now())
            }
            delay(30_000)
        }
    }
    LaunchedEffect(Unit) {
        if (App.session != null) App.scheduleTermine()
    }
    LaunchedEffect(Unit) {
        App.durchsagenZeigen()   // schon geladene fällige Durchsagen sofort, nicht erst nach dem Abgleich
        App.refresh()
        var runde = 0
        while (true) {
            App.flush()
            runde++
            // alle 2 Minuten Touren/Objekte/Admin-Änderungen holen – eine offene Tour übernimmt neue Objekte von selbst
            App.durchsagenHolen()   // Durchsagen der Leitstelle alle 30 Sekunden
            if (runde % 4 == 0) App.refresh()
            delay(30_000)
        }
    }
    var exitDlg by remember { mutableStateOf(false) }
    var pwDlg by remember { mutableStateOf(false) }
    BackHandler(enabled = screen is Screen.Settings) {
        screen = if (App.session != null) Screen.Tour else Screen.Start
    }
    // Zurück-Taste auf Start/Tour: nachfragen, damit die App nicht versehentlich geschlossen wird
    BackHandler(enabled = screen is Screen.Start) { exitDlg = true }
    // Laufende Kontrolle: Zurück-Taste schließt NICHTS, die App geht nur in den Hintergrund. Beenden nur über "Kontrolle beenden".
    BackHandler(enabled = screen is Screen.Tour) {
        Toast.makeText(ctx, "Kontrolle läuft weiter. Zum Beenden unten „Kontrolle beenden“ drücken.", Toast.LENGTH_LONG).show()
        ctx.findActivity()?.moveTaskToBack(true)
    }
    // Durchsage der Leitstelle: Popup über jeder Seite, bleibt bis „Gelesen“ (auch während der Tour)
    App.offeneDurchsagen.firstOrNull()?.let { ds ->
        AlertDialog(
            onDismissRequest = {},
            title = { Text("📢 Durchsage der Leitstelle") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    Text(ds.text, style = MaterialTheme.typography.bodyLarge)
                    val weitere = App.offeneDurchsagen.size - 1
                    if (weitere > 0) Text("\n+ $weitere weitere Durchsage(n) danach", style = MaterialTheme.typography.bodySmall)
                }
            },
            confirmButton = { TextButton(onClick = { App.durchsageGelesen(ds) }) { Text("Gelesen") } },
        )
    }
    if (exitDlg) {
        AlertDialog(
            onDismissRequest = { exitDlg = false },
            title = { Text("App schließen?") },
            text = {
                Text(
                    (if (App.session != null) "Die laufende Kontrolle bleibt gespeichert. " else "") +
                        (if (App.pending > 0) "${App.pending} Eintrag/Einträge sind noch nicht gesendet und werden automatisch nachgesendet, sobald Internet da ist." else "Alles ist gesendet.")
                )
            },
            confirmButton = { TextButton(onClick = { exitDlg = false; ctx.findActivity()?.finish() }) { Text("Schließen") } },
            dismissButton = { TextButton(onClick = { exitDlg = false }) { Text("Abbrechen") } },
        )
    }
    BackHandler(enabled = screen is Screen.Admin) { screen = if (App.session != null) Screen.Tour else Screen.Start }
    if (pwDlg) {
        PasswordDialog(onDismiss = { pwDlg = false }, onOk = { pwDlg = false; screen = Screen.Settings })
    }
    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        Box(Modifier.fillMaxSize().safeDrawingPadding()) {
            when (val s = screen) {
                is Screen.Settings -> SettingsScreen(onDone = {
                    screen = if (App.session != null) Screen.Tour else Screen.Start
                })
                is Screen.Start -> StartScreen(
                    onStarted = { screen = Screen.Tour },
                    onAdmin = { screen = Screen.Admin },
                    onSettings = {
                        when {
                            App.settingsHash.isNotBlank() -> pwDlg = true
                            App.url.isBlank() -> screen = Screen.Settings  // allererste Einrichtung
                            else -> Toast.makeText(
                                ctx, "Einstellungen gesperrt: Die Leitstelle hat noch kein Passwort festgelegt oder die App muss einmal online aktualisieren.",
                                Toast.LENGTH_LONG,
                            ).show()
                        }
                    },
                )
                is Screen.Alarm -> AlarmScreen(onBack = { screen = Screen.Tour })
                is Screen.Admin -> AdminScreen(onBack = { screen = if (App.session != null) Screen.Tour else Screen.Start })
                is Screen.Tour -> TourScreen(
                    onObjekt = { screen = Screen.Obj(it) },
                    onAnsicht = { id, nr -> screen = Screen.Ansicht(id, nr) },
                    onAlarm = { screen = Screen.Alarm },
                    onAdmin = { screen = Screen.Admin },
                    onEnd = { screen = Screen.Start },
                )
                is Screen.Obj -> ObjektScreen(
                    id = s.id,
                    onBack = { screen = Screen.Tour },
                    onOtherObjekt = { screen = Screen.Obj(it) },
                )
                is Screen.Ansicht -> AnsichtScreen(id = s.id, nr = s.nr, onBack = { screen = Screen.Tour })
            }
        }
    }
}

@Composable
fun StatusLine() {
    val offen = if (App.pending > 0) "  •  ${App.pending} noch nicht gesendet" else ""
    Text("${App.status}$offen", style = MaterialTheme.typography.bodySmall)
}

/** Auswahl wie bei Fahrer/Fahrzeug: Antippen wählt und schließt das Fenster. Wert = Kürzel ("3"); "sperren" = beim anderen Mitarbeiter schon vergeben. */
@Composable
fun MultiPicker(label: String, options: List<String>, value: String, sperren: String = "", onChange: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    val gewaehlt = value.split(",").filter { it.isNotBlank() }
    val belegt = sperren.split(",").filter { it.isNotBlank() }.toSet()
    Box(Modifier.fillMaxWidth()) {
        OutlinedTextField(
            value = gewaehlt.joinToString(", ").ifEmpty { "–" }, onValueChange = {}, readOnly = true,
            label = { Text(label) }, modifier = Modifier.fillMaxWidth(), trailingIcon = { Text("▾") },
        )
        Box(Modifier.matchParentSize().clickable { open = true })
    }
    if (open) {
        AlertDialog(
            onDismissRequest = { open = false },
            title = { Text(label) },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    options.forEach { o ->
                        val frei = o !in belegt
                        Row(
                            Modifier.fillMaxWidth().clickable(enabled = frei) { onChange(o); open = false },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected = o in gewaehlt, enabled = frei, onClick = null)
                            Text(o + if (frei) "" else "  (beim anderen vergeben)", Modifier.padding(start = 8.dp, top = 10.dp, bottom = 10.dp))
                        }
                    }
                }
            },
            confirmButton = {},
            dismissButton = { TextButton(onClick = { onChange(""); open = false }) { Text("Keine") } },
        )
    }
}

@Composable
fun Picker(label: String, value: String, options: List<String>, onChange: (String) -> Unit) {
    if (options.isEmpty()) {
        OutlinedTextField(
            value = value, onValueChange = onChange, label = { Text(label) },
            modifier = Modifier.fillMaxWidth(), singleLine = true,
        )
        return
    }
    var open by remember { mutableStateOf(false) }
    Box(Modifier.fillMaxWidth()) {
        OutlinedTextField(
            value = value, onValueChange = {}, readOnly = true, label = { Text(label) },
            modifier = Modifier.fillMaxWidth(), trailingIcon = { Text("▾") },
        )
        Box(Modifier.matchParentSize().clickable { open = true })
    }
    // Auswahl als mittiges Fenster mit Laufleiste (das frühere Aufklapp-Menü sprang bei langen Listen
    // an den oberen Bildschirmrand und verdeckte das Feld)
    if (open) {
        AlertDialog(
            onDismissRequest = { open = false },
            title = { Text(label) },
            text = {
                LazyColumn(Modifier.heightIn(max = 420.dp)) {
                    items(options) { o ->
                        Row(
                            Modifier.fillMaxWidth().clickable { onChange(o); open = false }.padding(vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected = o == value, onClick = { onChange(o); open = false })
                            Text(o, Modifier.padding(start = 4.dp))
                        }
                    }
                }
            },
            confirmButton = {},
            dismissButton = { TextButton(onClick = { open = false }) { Text("Abbrechen") } },
        )
    }
}

/** Mehrzeiliges Textfeld mit Vorschlägen beim Tippen (frühere Texte + Textbausteine der Leitstelle). Antippen übernimmt den Text. */
@Composable
fun TextMitVorschlag(value: String, onChange: (String) -> Unit, label: String, minLines: Int = 3) {
    var gewaehlt by remember { mutableStateOf("") }
    OutlinedTextField(
        value = value, onValueChange = onChange, label = { Text(label) },
        modifier = Modifier.fillMaxWidth(), minLines = minLines,
    )
    val v = if (value == gewaehlt) emptyList() else remember(value) { App.vorschlaege(value) }
    if (v.isNotEmpty()) {
        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(vertical = 4.dp)) {
                Text("Vorschläge – antippen zum Übernehmen", Modifier.padding(horizontal = 12.dp),
                    style = MaterialTheme.typography.labelSmall)
                v.forEach { s ->
                    Text(s, Modifier.fillMaxWidth().clickable { gewaehlt = s; onChange(s) }.padding(horizontal = 12.dp, vertical = 8.dp),
                        maxLines = 2)
                }
            }
        }
    }
}

// ---------------------------------------------------------------------- Einstellungen
@Composable
fun SettingsScreen(onDone: () -> Unit) {
    val scope = rememberCoroutineScope()
    var url by remember { mutableStateOf(App.url) }
    var user by remember { mutableStateOf(App.user) }
    var pass by remember { mutableStateOf(App.pass) }
    var folder by remember { mutableStateOf(App.folder) }
    var revier by remember { mutableStateOf(App.revier.toString()) }
    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Einstellungen", style = MaterialTheme.typography.headlineSmall)
        OutlinedTextField(url, { url = it }, label = { Text("Nextcloud-URL (https://…)") },
            modifier = Modifier.fillMaxWidth(), singleLine = true)
        OutlinedTextField(user, { user = it }, label = { Text("Benutzer") },
            modifier = Modifier.fillMaxWidth(), singleLine = true)
        OutlinedTextField(pass, { pass = it }, label = { Text("App-Passwort") },
            modifier = Modifier.fillMaxWidth(), singleLine = true, visualTransformation = PasswordVisualTransformation())
        OutlinedTextField(folder, { folder = it }, label = { Text("Ordner in Nextcloud") },
            modifier = Modifier.fillMaxWidth(), singleLine = true)
        Picker("Revier dieses Handys (jedes Handy ein eigenes)", revier, App.reviere) { revier = it }
        StatusLine()
        Button(onClick = {
            App.url = url; App.user = user; App.pass = pass; App.folder = folder
            App.revier = revier
            scope.launch { App.refresh(); App.flush() }
            onDone()
        }, modifier = Modifier.fillMaxWidth()) { Text("Speichern") }
    }
}

// ---------------------------------------------------------------------- Start
@Composable
fun StartScreen(onStarted: () -> Unit, onAdmin: () -> Unit, onSettings: () -> Unit) {
    val scope = rememberCoroutineScope()
    val frei = "Freie Kontrolle (alle Objekte)"
    val alleTouren = App.tourenJetzt()
    var tour by remember { mutableStateOf<Tour?>(null) }
    // Felder starten leer: jeder trägt Namen, Funk, Bodycam und Fahrzeug selbst ein
    var fahrer by remember { mutableStateOf("") }
    val touren = alleTouren.sortedByDescending { fahrer.isNotBlank() && fahrer in App.fahrerVon(it) }   // eigene Tour zuerst
    var beifahrer by remember { mutableStateOf("") }
    var funk by remember { mutableStateOf("") }
    var bodycam by remember { mutableStateOf("") }
    var bfunk by remember { mutableStateOf("") }
    var bbodycam by remember { mutableStateOf("") }
    var fahrzeug by remember { mutableStateOf("") }
    var adminDlg by remember { mutableStateOf(false) }
    if (adminDlg) AdminLoginDialog(onDismiss = { adminDlg = false }, onOk = { adminDlg = false; onAdmin() })
    // Wer fährt gerade welche Tour? Eine Tour, die ein anderer fährt, ist gesperrt (der Admin darf trotzdem).
    LaunchedEffect(Unit) { App.ladeFahrerStatus() }
    val belegt = App.belegteTouren()
    fun tourText(t: Tour) = t.name + (App.fahrerVon(t).takeIf { it.isNotEmpty() }?.let { "  → " + it.joinToString(" / ") } ?: "") +
        (belegt[t.name]?.let { b -> "  🔒 " + b.ifBlank { "belegt" } } ?: "")
    var uebernommen by remember { mutableStateOf("") }   // Tour, deren Sperre der Fahrer bewusst aufgehoben hat
    val gesperrt = tour?.let { t -> belegt.containsKey(t.name) && belegt[t.name] != fahrer && uebernommen != t.name && !App.adminAktiv } ?: false

    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        // Einstellungen: lange auf die Überschrift drücken (Passwort wird abgefragt)
        Text("Wächterkontrolle", style = MaterialTheme.typography.headlineMedium,
            modifier = Modifier.pointerInput(Unit) { detectTapGestures(onLongPress = { onSettings() }) })
        StatusLine()
        // Administrator: lange auf die Versionsnummer drücken (nur mit Admin-Passwort)
        Text("Version ${App.versionName()}", style = MaterialTheme.typography.bodySmall,
            modifier = Modifier.pointerInput(Unit) { detectTapGestures(onLongPress = { if (App.adminAktiv) onAdmin() else adminDlg = true }) })
        if (App.adminAktiv) OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = onAdmin) { Text("🛠 Administrator – Touren verwalten") }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { scope.launch { App.refresh() } }) { Text("Aktualisieren") }
            OutlinedButton(onClick = { scope.launch { App.flush() } }) { Text("Jetzt senden") }
        }
        if (touren.isEmpty() && (App.nurFreigegeben || App.tagesplanung))
            Text("Für heute ist keine Tour geplant oder freigegeben. Bitte bei der Leitstelle melden – bis dahin „Freie Kontrolle“.",
                color = MaterialTheme.colorScheme.error)
        Picker("Name Fahrer", fahrer, App.mitarbeiter) { f ->
            fahrer = f
            // eingeteilte Tour vorschlagen; eine andere lässt sich darunter wählen (Tausch)
            alleTouren.firstOrNull { f in App.fahrerVon(it) && (belegt[it.name] ?: f) == f }?.let { tour = it }
        }
        Picker("Tour", tour?.let { tourText(it) } ?: frei, listOf(frei) + touren.map { tourText(it) }) { n ->
            tour = touren.firstOrNull { n == tourText(it) }
            tour?.let { t -> if (fahrer.isBlank()) App.fahrerVon(t).singleOrNull()?.let { z -> if (z in App.mitarbeiter) fahrer = z } }
        }
        tour?.let { t -> App.beendeteTour(t.id)?.let { a ->
            val erl = a.objekte.distinct().sumOf { o -> minOf(a.besuche[o] ?: 0, a.objekte.count { it == o }) }
            Text("Diese Tour wurde heute schon teilweise gefahren: $erl von ${a.objekte.size} Stopps sind erledigt. " +
                "Sie machen dort weiter.", style = MaterialTheme.typography.bodySmall, color = KNOPF_GRUEN, fontWeight = FontWeight.Bold)
        } }
        if (gesperrt) Text("Diese Tour fährt gerade ${belegt[tour?.name].orEmpty().ifBlank { "jemand anderes" }}. Bitte eine andere Tour wählen " +
            "– oder oben den eigenen Namen als Fahrer eintragen, wenn Sie diese Tour selbst fortsetzen.",
            color = MaterialTheme.colorScheme.error, fontWeight = FontWeight.Bold)
        tour?.let { t -> if (gesperrt && App.tourVermutlichVergessen(t.name)) {
            Text("Seit über 2 Stunden gab es auf dieser Tour keine Meldung. Vielleicht wurde das Beenden vergessen – bitte kurz nachfragen.",
                style = MaterialTheme.typography.bodySmall)
            OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { uebernommen = t.name }) { Text("Tour trotzdem übernehmen") }
        } }
        tour?.let { t -> App.fahrerVon(t).takeIf { it.isNotEmpty() && fahrer !in it }?.let { Text("Diese Tour ist eingeteilt für: ${it.joinToString(" / ")}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.tertiary) } }
        val beiOptions = if (App.mitarbeiter.isEmpty()) emptyList() else listOf("–") + App.mitarbeiter
        Picker("Name Beifahrer", beifahrer, beiOptions) { beifahrer = if (it == "–") "" else it }
        Text("Ausrüstung Fahrer", style = MaterialTheme.typography.titleSmall)
        MultiPicker("Funkgerät", App.funkgeraete, funk, sperren = bfunk) { funk = it }
        MultiPicker("Bodycam", App.bodycams, bodycam, sperren = bbodycam) { bodycam = it }
        if (beifahrer.isNotBlank()) {
            Text("Ausrüstung Beifahrer", style = MaterialTheme.typography.titleSmall)
            MultiPicker("Funkgerät", App.funkgeraete, bfunk, sperren = funk) { bfunk = it }
            MultiPicker("Bodycam", App.bodycams, bbodycam, sperren = bodycam) { bbodycam = it }
        }
        // „Kein PKW“: Kontrolle zu Fuß oder ohne Fahrzeug
        val fzListe = App.fahrzeuge
        Picker("Fahrzeug", fahrzeug, if (fzListe.isEmpty()) emptyList() else fzListe + OHNE_PKW) { fahrzeug = it }
        if (fzListe.isEmpty() && fahrzeug != OHNE_PKW) TextButton(onClick = { fahrzeug = OHNE_PKW }) { Text("🚶 $OHNE_PKW") }
        Button(
            enabled = !gesperrt && fahrer.isNotBlank() && fahrzeug.isNotBlank(),
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
            onClick = {
                App.saveLast("fahrer", fahrer); App.saveLast("beifahrer", beifahrer); App.saveLast("funk", funk)
                App.saveLast("bodycam", bodycam); App.saveLast("fahrzeug", fahrzeug)
                if (beifahrer.isBlank()) { bfunk = ""; bbodycam = "" }
                App.saveLast("bfunk", bfunk); App.saveLast("bbodycam", bbodycam)
                App.startEinsatz(tour, fahrer, beifahrer, funk, bodycam, fahrzeug, bfunk, bbodycam)
                onStarted()
            },
        ) { Text("Kontrolle starten") }
    }
}

// ---------------------------------------------------------------------- Tour
private const val KOPF = "_kopf"     // Listenkopf (Tourangaben) – kein Objekt
private const val FUSS = "_fuss"     // Listenende (Knöpfe) – kein Objekt
private const val LISTE_VERSATZ = 1  // Anzahl Einträge vor dem ersten Objekt in der LazyColumn

@Composable
fun TourScreen(onObjekt: (String) -> Unit, onAnsicht: (String, Int) -> Unit, onAlarm: () -> Unit,
               onAdmin: () -> Unit, onEnd: () -> Unit) {
    val s = App.session ?: return
    val ctx = LocalContext.current
    var confirm by remember { mutableStateOf(false) }
    var addDlg by remember { mutableStateOf(false) }
    var skip by remember { mutableStateOf<Pair<String, Int>?>(null) }
    var now by remember { mutableStateOf(java.time.LocalDateTime.now()) }
    LaunchedEffect(Unit) {
        while (true) {
            now = java.time.LocalDateTime.now()
            delay(20_000)
        }
    }
    // Fest oben nur Alarmfahrt und Termin-Warnungen (QR-Scan gibt es im Objekt). Kopfangaben und die unteren Knöpfe laufen
    // mit der Objektliste mit, damit auch auf Handys mit großer Schrift/kleiner Anzeige genug Liste sichtbar ist.
    Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(modifier = Modifier.weight(1f).heightIn(min = 48.dp), onClick = onAlarm) { Text("🚨 Alarmfahrt") }
        }
        // Hinweise zu festen Terminen (Vorwarnung, jetzt fällig, überfällig)
        App.anstehend(now).forEach { a ->
            val o = App.objekte[a.oid]
            val name = o?.name ?: s.namen[a.oid] ?: ""
            val (bg, headline) = when (a.state) {
                0 -> Color(0xFF5C4A00) to "In ${a.minuten} Min fällig (${a.zeit} Uhr)"
                1 -> Color(0xFF1F5D3A) to "Jetzt fällig (${a.zeit} Uhr)"
                else -> Color(0xFF6B1E1E) to "ÜBERFÄLLIG seit ${-a.minuten} Min (${a.zeit} Uhr)"
            }
            Card(
                Modifier.fillMaxWidth().clickable { onObjekt(a.oid) },
                colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = bg),
            ) {
                Column(Modifier.padding(12.dp)) {
                    Text(headline, fontWeight = FontWeight.Bold)
                    Text("Objekt ${a.oid} $name" + if (a.state == 0) " muss gleich angefahren werden" else " jetzt anfahren")
                }
            }
        }
        val planned = s.objekte.size
        val erledigt = s.objekte.distinct().sumOf { minOf(s.besuche[it] ?: 0, s.objekte.count { x -> x == it }) }
        val listState = rememberLazyListState()
        val scope = rememberCoroutineScope()
        var dragKey by remember { mutableStateOf<String?>(null) }
        var dragDy by remember { mutableStateOf(0f) }
        val keys = s.objekte.mapIndexed { i, id -> "$id#${s.objekte.subList(0, i + 1).count { it == id }}" }
        // Gezogenes Objekt mit dem Nachbarn tauschen, sobald seine Mitte über diesem liegt
        fun tauschen(key: String) {
            val info = listState.layoutInfo.visibleItemsInfo
            val cur = info.firstOrNull { it.key == key } ?: return
            // Tauschen erst, wenn die Kante des gezogenen Objekts die Mitte des Nachbarn überschreitet. Mit „Mitte in Nachbar“ kippte der
            // Tausch bei unterschiedlich hohen Karten sofort zurück (Objekt zitterte hin und her).
            val oben = cur.offset + dragDy
            val unten = oben + cur.size
            val target = info.firstOrNull { it.index == cur.index - 1 && it.key != KOPF && oben < it.offset + it.size / 2f }
                ?: info.firstOrNull { it.index == cur.index + 1 && it.key != FUSS && unten > it.offset + it.size / 2f }
                ?: return
            val neuOffset = if (target.index < cur.index) target.offset else target.offset + target.size - cur.size
            // Die Liste hält sonst ihr oberstes Element fest: Ist das gezogene oder das getauschte Objekt gerade das oberste,
            // springt sie nach dem Tausch um eine Position zurück – nach oben ziehen kam so kaum voran. Position beibehalten.
            val erstes = listState.firstVisibleItemIndex
            if (cur.index == erstes || target.index == erstes) {
                listState.requestScrollToItem(erstes, listState.firstVisibleItemScrollOffset)
            }
            App.moveObjektTo(cur.index - LISTE_VERSATZ, target.index - LISTE_VERSATZ)
            dragDy -= (neuOffset - cur.offset)
        }
        // Beim Ziehen am oberen/unteren Rand: Liste läuft mit (auch wenn der Finger stillsteht), schneller je näher am Rand
        LaunchedEffect(dragKey) {
            val key = dragKey ?: return@LaunchedEffect
            while (dragKey == key) {
                val li = listState.layoutInfo
                val cur = li.visibleItemsInfo.firstOrNull { it.key == key }
                if (cur != null) {
                    val center = cur.offset + cur.size / 2f + dragDy
                    val zone = (li.viewportEndOffset - li.viewportStartOffset) * 0.18f
                    val oben = center - li.viewportStartOffset
                    val unten = li.viewportEndOffset - center
                    val tempo = when {
                        oben < zone -> -(1f - oben.coerceAtLeast(0f) / zone) * 40f - 4f
                        unten < zone -> (1f - unten.coerceAtLeast(0f) / zone) * 40f + 4f
                        else -> 0f
                    }
                    if (tempo != 0f) {
                        val gelaufen = listState.scrollBy(tempo)
                        dragDy += gelaufen          // Objekt bleibt unter dem Finger
                        if (gelaufen != 0f) tauschen(key)
                    }
                }
                delay(16)
            }
        }
        // Beim Öffnen (auch nach Neustart der App) zum zuletzt erledigten Objekt springen – das nächste steht darunter
        LaunchedEffect(Unit) {
            val letzt = s.letzterBesuch.maxByOrNull { it.value }?.key ?: return@LaunchedEffect
            val nr = (s.besuche[letzt] ?: 0).coerceAtLeast(1)
            val i = keys.indexOf("$letzt#$nr").takeIf { it >= 0 } ?: s.objekte.lastIndexOf(letzt)
            if (i >= 0) listState.scrollToItem(i + LISTE_VERSATZ)
        }
        LazyColumn(Modifier.weight(1f), state = listState, verticalArrangement = Arrangement.spacedBy(8.dp)) {
            item(key = KOPF) {   // Listeneintrag 0 – beim Ziehen über LISTE_VERSATZ berücksichtigt
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(s.tourName, style = MaterialTheme.typography.headlineSmall)
                    Text(
                        s.fahrer + (if (s.beifahrer.isNotBlank()) " / ${s.beifahrer}" else "") +
                            " • ${s.fahrzeug}" + (if (s.funk.isNotBlank()) " • Funk ${s.funk}" else "") +
                            (if (s.bodycam.isNotBlank()) " • Bodycam ${s.bodycam}" else "") +
                            (if (s.bfunk.isNotBlank()) " • Beifahrer Funk ${s.bfunk}" else "") +
                            (if (s.bbodycam.isNotBlank()) " • Beifahrer Bodycam ${s.bbodycam}" else ""),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    StatusLine()
                    if (App.adminAktiv) OutlinedButton(modifier = Modifier.fillMaxWidth().heightIn(min = 44.dp), onClick = onAdmin) { Text("🛠 Administrator") }
                    OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { addDlg = true }) { Text("+ Objekt hinzufügen") }
                    Text("Erledigt: $erledigt von $planned Stopps", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Bold)
                    Text("Reihenfolge ändern: die drei Striche rechts lange gedrückt halten und ziehen.", style = MaterialTheme.typography.bodySmall)
                }
            }
            itemsIndexed(s.objekte, key = { i, _ -> keys[i] }) { index, id ->
                val key = keys[index]
                val dragging = dragKey == key
                val o = App.objekte[id]
                val count = s.besuche[id] ?: 0
                val k = s.objekte.subList(0, index + 1).count { it == id }  // wievielter Stopp dieses Objekts
                val total = s.objekte.count { it == id }
                val done = count >= k
                val uebersprungen = "$id#$k" in s.nicht
                val last = s.letzterBesuch[id]?.let {
                    java.time.Instant.ofEpochMilli(it).atZone(java.time.ZoneId.systemDefault())
                        .format(java.time.format.DateTimeFormatter.ofPattern("HH:mm"))
                }
                Card(
                    Modifier.fillMaxWidth().zIndex(if (dragging) 1f else 0f)
                        .graphicsLayer { translationY = if (dragging) dragDy else 0f }
                        .clickable(enabled = dragKey == null) {
                            // Abgeschlossene Kontrolle: nur ansehen und ggf. Nachtrag
                            if (App.besuchAbgeschlossen(id, k)) onAnsicht(id, k) else onObjekt(id)
                        },
                ) {
                    Row(Modifier.padding(start = 12.dp, top = 12.dp, bottom = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                        StoppSymbol(when {
                            uebersprungen -> StoppStand.NICHT
                            s.aktiverBesuch == id && count == k -> StoppStand.HIER   // Besuch läuft noch (vor „Fertig“)
                            done -> StoppStand.ERLEDIGT
                            else -> StoppStand.OFFEN
                        })
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(id, fontWeight = FontWeight.Bold)
                            Text(o?.name ?: s.namen[id] ?: "(eigene ID)")
                            if (!o?.adresse.isNullOrBlank()) Text(o!!.adresse, style = MaterialTheme.typography.bodySmall)
                            App.zeitenHeute(id)?.let { z -> Text("🕒 Objektzeiten heute (geändert): $z Uhr", fontWeight = FontWeight.Bold,
                                color = Color(0xFFB26A00), style = MaterialTheme.typography.bodySmall) }
                            if (App.zeitenHeute(id) == null) o?.fenster?.filter { it.tage.isEmpty() || java.time.LocalDate.now().dayOfWeek.value in it.tage }?.forEach { f ->
                                val an = f.aktiv(java.time.LocalDateTime.now())
                                Text("Besetzt ${f.text()}" + if (an) " – JETZT" else "", fontWeight = if (an) FontWeight.Bold else FontWeight.Normal,
                                    color = if (an) MaterialTheme.colorScheme.tertiary else MaterialTheme.colorScheme.onSurface,
                                    style = MaterialTheme.typography.bodySmall)
                            }
                            if ("$id#$k" in s.aufschluss) Text("🔓 Hier Objekt aufschließen", fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.tertiary)
                            if ("$id#$k" in s.verschluss) Text("🔒 Hier Objekt verschließen", fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.tertiary)
                            if (o != null && o.plan.isNotEmpty()) Text("📅 Heute: " + App.planKurz(o, id, k), fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.tertiary, style = MaterialTheme.typography.bodySmall)
                            App.stoppInfo(id, k)?.let { Text("⚠ Info: $it", fontWeight = FontWeight.Bold, color = MaterialTheme.colorScheme.tertiary) }
                            if (!o?.hinweis.isNullOrBlank()) Text("⚠ Hinweis beachten", fontWeight = FontWeight.Bold,
                                color = MaterialTheme.colorScheme.tertiary)
                            App.besonderheitenFuer(id).forEach { b ->
                                Text("⚠ ${b.text} (bis ${b.bisText()})", fontWeight = FontWeight.Bold, color = Color(0xFFB26A00))
                            }
                            if (uebersprungen) Text("Nicht durchgeführt", style = MaterialTheme.typography.bodySmall)
                            if (total > 1) {
                                Text("Stopp $k von $total • Besuche: $count von $total geplant" + (if (last != null) ", zuletzt $last" else ""),
                                    style = MaterialTheme.typography.bodySmall)
                            } else if (count > 0 && !uebersprungen) {
                                Text("$count× besucht, zuletzt $last", style = MaterialTheme.typography.bodySmall)
                            }
                            if (o != null && o.termine.isNotEmpty()) {
                                Text("Feste Zeiten: " + o.termine.joinToString(", ") { it.zeit }, style = MaterialTheme.typography.bodySmall)
                            }
                            if (!done) TextButton(onClick = { skip = id to k }) { Text("Nicht durchgeführt …") }
                        }
                        // Griff: lange drücken und ziehen, auch über mehrere Positionen
                        Box(
                            Modifier.size(56.dp).pointerInput(key) {
                                detectDragGesturesAfterLongPress(
                                    onDragStart = { dragKey = key; dragDy = 0f },
                                    onDrag = { change, amount ->
                                        change.consume()
                                        dragDy += amount.y
                                        tauschen(key)   // Mitlaufen am Rand: LaunchedEffect(dragKey) oben
                                    },
                                    onDragEnd = { dragKey = null; dragDy = 0f },
                                    onDragCancel = { dragKey = null; dragDy = 0f },
                                )
                            },
                            contentAlignment = Alignment.Center,
                        ) {
                            Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
                                repeat(3) {
                                    Box(Modifier.width(28.dp).height(3.dp).background(MaterialTheme.colorScheme.onSurfaceVariant))
                                }
                            }
                        }
                    }
                }
            }
            item(key = FUSS) {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { addDlg = true }) { Text("+ Objekt hinzufügen") }
                    OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { confirm = true }) { Text("Kontrolle beenden") }
                }
            }
        }
    }
    skip?.let { (oid, _) ->
        val gruende = listOf("Alarmfahrt / keine Zeit", "Keine Zeit (Verspätung)", "Zugang nicht möglich", "Kunde hat abgesagt",
            "Auf Anweisung der Leitstelle", "Wetterbedingt keine Kontrolle möglich", "Unvorhergesehenes Ereignis", "Sonstiges")
        val mitBemerkung = setOf("Unvorhergesehenes Ereignis", "Sonstiges") // Bemerkung Pflicht
        var grund by remember(oid) { mutableStateOf("") }
        var freitext by remember(oid) { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { skip = null },
            title = { Text("Objekt $oid nicht durchgeführt") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    Text("Grund auswählen – er erscheint in der Auswertung.")
                    gruende.forEach { g ->
                        Row(Modifier.fillMaxWidth().clickable { grund = g }, verticalAlignment = Alignment.CenterVertically) {
                            RadioButton(selected = grund == g, onClick = { grund = g })
                            Text(g)
                        }
                    }
                    OutlinedTextField(freitext, { freitext = it }, label = { Text("Bemerkung" + if (grund in mitBemerkung) " (Pflicht)" else "") },
                        modifier = Modifier.fillMaxWidth())
                }
            },
            confirmButton = {
                TextButton(
                    enabled = grund.isNotBlank() && (grund !in mitBemerkung || freitext.isNotBlank()),
                    onClick = {
                        App.nichtDurchgefuehrt(oid, grund + if (freitext.isNotBlank()) ": ${freitext.trim()}" else "")
                        skip = null
                        Toast.makeText(ctx, "Eingetragen: nicht durchgeführt", Toast.LENGTH_SHORT).show()
                    },
                ) { Text("Speichern") }
            },
            dismissButton = { TextButton(onClick = { skip = null }) { Text("Abbrechen") } },
        )
    }
    if (addDlg) {
        AddObjektDialog(
            onDismiss = { addDlg = false },
            onAdd = { oid, grund, name -> addDlg = false; App.addObjekt(oid, grund, name); onObjekt(oid.trim()) },
        )
    }
    if (confirm) {
        AlertDialog(
            onDismissRequest = { confirm = false },
            title = { Text("Kontrolle wirklich beenden?") },
            text = {
                val offen = s.objekte.size - s.objekte.distinct().sumOf { minOf(s.besuche[it] ?: 0, s.objekte.count { x -> x == it }) }
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    Text(
                        (if (offen > 0) "ACHTUNG: Es sind noch $offen Stopp(s) offen!\n\n" else "") +
                            "Die Endzeit wird eingetragen und alle Einträge und Fotos werden an die Leitstelle gesendet. " +
                            "Danach ist die Kontrolle abgeschlossen.\n\nAus Versehen gedrückt? Dann „Abbrechen“."
                    )
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    confirm = false
                    App.endEinsatz()
                    Toast.makeText(ctx, "Kontrolle beendet – Daten werden automatisch gesendet (auch später, falls gerade kein Netz)", Toast.LENGTH_LONG).show()
                    onEnd()
                }) { Text("Ja, beenden") }
            },
            dismissButton = { TextButton(onClick = { confirm = false }) { Text("Abbrechen") } },
        )
    }
}

// ---------------------------------------------------------------------- Alarmfahrt
/** Startet die Google-Maps-Navigation zur Adresse; ohne Google Maps öffnet sich die Route im Browser bzw. einer anderen Karten-App. */
fun navigation(ctx: android.content.Context, adresse: String) {
    val q = android.net.Uri.encode(adresse)
    val gm = android.content.Intent(android.content.Intent.ACTION_VIEW, android.net.Uri.parse("google.navigation:q=$q"))
        .setPackage("com.google.android.apps.maps")
    val web = android.content.Intent(android.content.Intent.ACTION_VIEW,
        android.net.Uri.parse("https://www.google.com/maps/dir/?api=1&destination=$q&travelmode=driving"))
    try {
        ctx.startActivity(gm)
    } catch (e: android.content.ActivityNotFoundException) {
        try { ctx.startActivity(web) } catch (e2: Exception) {
            Toast.makeText(ctx, "Keine Karten-App gefunden", Toast.LENGTH_LONG).show()
        }
    }
}

@Composable
fun AlarmScreen(onBack: () -> Unit) {
    val ctx = LocalContext.current
    var oid by rememberSaveable { mutableStateOf("") }
    var name by rememberSaveable { mutableStateOf("") }
    var ankunft by rememberSaveable { mutableStateOf("") }
    var vork by rememberSaveable { mutableStateOf("") }
    var mass by rememberSaveable { mutableStateOf("") }
    var wichtig by rememberSaveable { mutableStateOf(false) }
    var leave by remember { mutableStateOf(false) }
    // "101" findet auch "0101" (wenn eindeutig)
    val bekannt = App.objekte[oid.trim()] ?: oid.trim().trimStart('0').takeIf { it.isNotEmpty() }?.let { k ->
        App.objekte.values.filter { it.id.trimStart('0') == k }.singleOrNull()
    }
    val begonnen = ankunft.isNotEmpty() || vork.isNotBlank() || mass.isNotBlank()
    BackHandler { if (begonnen) leave = true else onBack() }
    Column(Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text("🚨 Alarmfahrt", style = MaterialTheme.typography.headlineSmall)
        OutlinedTextField(oid, { oid = it }, label = { Text("Objekt-ID") }, singleLine = true, enabled = ankunft.isEmpty(),
            modifier = Modifier.fillMaxWidth())
        if (bekannt != null) {
            Text(bekannt.name, style = MaterialTheme.typography.titleMedium)
            if (bekannt.adresse.isNotBlank()) {
                Text("📍 ${bekannt.adresse}", fontWeight = FontWeight.Bold)
                Button(modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { navigation(ctx, bekannt.adresse) }) {
                    Text("Navigation starten (Google Maps)")
                }
            } else {
                Text("Keine Adresse hinterlegt", style = MaterialTheme.typography.bodySmall)
            }
            if (bekannt.hinweis.isNotBlank()) Text("⚠ Hinweis: ${bekannt.hinweis}", fontWeight = FontWeight.Bold, color = MaterialTheme.colorScheme.tertiary)
        } else if (oid.isNotBlank()) {
            OutlinedTextField(name, { name = it }, label = { Text("Name / Bezeichnung (neue ID, freiwillig)") }, modifier = Modifier.fillMaxWidth())
        }
        Button(
            enabled = oid.isNotBlank() && ankunft.isEmpty(),
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
            onClick = {
                ankunft = java.time.LocalTime.now().format(java.time.format.DateTimeFormatter.ofPattern("HH:mm"))
                bekannt?.let { oid = it.id }  // volle ID speichern
                App.alarmAnkunft(oid, name, ankunft)
            },
        ) { Text(if (ankunft.isEmpty()) "Am Objekt angekommen" else "Angekommen um $ankunft Uhr ✓") }
        TextMitVorschlag(vork, { vork = it }, "Vorkommnis")
        TextMitVorschlag(mass, { mass = it }, "Maßnahme")
        Row(verticalAlignment = Alignment.CenterVertically) {
            Switch(checked = wichtig, onCheckedChange = { wichtig = it })
            Spacer(Modifier.width(10.dp))
            Text("Wichtiges Ereignis (Leitstelle + Kunde)")
        }
        Button(
            enabled = oid.isNotBlank() && ankunft.isNotEmpty(),
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
            onClick = {
                App.merkeText(vork); App.merkeText(mass)
                App.alarmEnde(oid, name, ankunft, vork, mass, wichtig)
                Toast.makeText(ctx, "Alarmfahrt gespeichert", Toast.LENGTH_SHORT).show()
                onBack()
            },
        ) { Text("Alarmfahrt beendet – speichern") }
        if (ankunft.isEmpty()) Text("Erst „Am Objekt angekommen“ drücken, dann Vorkommnis und Maßnahme eintragen.", style = MaterialTheme.typography.bodySmall)
        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { if (begonnen) leave = true else onBack() }) { Text("Zurück zur Tour") }
    }
    if (leave) {
        AlertDialog(
            onDismissRequest = { leave = false },
            title = { Text("Alarmfahrt nicht abgeschlossen") },
            text = { Text("Die Ankunft wurde schon gemeldet. Ohne „Alarmfahrt beendet – speichern“ fehlen Vorkommnis und Maßnahme.") },
            confirmButton = { TextButton(onClick = { leave = false }) { Text("Weiter bearbeiten") } },
            dismissButton = { TextButton(onClick = { leave = false; onBack() }) { Text("Verwerfen") } },
        )
    }
}

// ---------------------------------------------------------------------- Objekt
@Composable
fun Thumb(path: String) {
    val bm = remember(path) {
        BitmapFactory.decodeFile(path, BitmapFactory.Options().apply { inSampleSize = 8 })
    }
    if (bm != null) Image(bm.asImageBitmap(), contentDescription = "Foto", modifier = Modifier.size(72.dp))
}

/** Höchstalter eines Fotos aus der Galerie (Beweiswert: nur Bilder vom aktuellen Einsatz). */
const val GALERIE_MAX_STUNDEN = 3L

/**
 * Zwei Knöpfe: „Foto aufnehmen“ (Standard-Kamera) und „Aus Galerie“. Über die Galerie lassen sich Bilder übernehmen,
 * die mit einer anderen Kamera-App gemacht wurden – z. B. der Nachtsichtkamera des Ulefone Armor, die fremde Apps
 * nicht direkt öffnen können. Galerie-Fotos werden nach cache/draft kopiert und laufen danach wie Kamerafotos weiter.
 */
@Composable
fun FotoKnoepfe(onFoto: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var camTarget by rememberSaveable { mutableStateOf<String?>(null) }
    val cam = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        val p = camTarget
        if (ok && p != null) onFoto(p) else p?.let { File(it).delete() }
        camTarget = null
    }
    val galerie = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        scope.launch {
            val (pfad, fehler) = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { galerieFotoKopieren(ctx, uri) }
            if (pfad != null) onFoto(pfad)
            if (fehler != null) Toast.makeText(ctx, fehler, Toast.LENGTH_LONG).show()
        }
    }
    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(modifier = Modifier.weight(1f).heightIn(min = 48.dp), onClick = {
                val f = File(ctx.cacheDir, "draft/${UUID.randomUUID()}.jpg").apply { parentFile?.mkdirs() }
                camTarget = f.path
                cam.launch(FileProvider.getUriForFile(ctx, "${ctx.packageName}.fileprovider", f))
            }) { Text("📷 Foto aufnehmen") }
            OutlinedButton(modifier = Modifier.weight(1f).heightIn(min = 48.dp), onClick = {
                galerie.launch(androidx.activity.result.PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
            }) { Text("🖼 Aus Galerie") }
        }
        Text("Nachtsicht: Foto mit der Kamera-App des Handys im Nachtsicht-Modus machen, dann hier „Aus Galerie“ wählen.",
            style = MaterialTheme.typography.bodySmall)
    }
}

/** Kopiert ein Galeriebild nach cache/draft. Ergebnis: Pfad oder null, dazu ggf. ein Hinweis/Fehlertext. */
fun galerieFotoKopieren(ctx: android.content.Context, uri: android.net.Uri): Pair<String?, String?> {
    val f = File(ctx.cacheDir, "draft/${UUID.randomUUID()}.jpg").apply { parentFile?.mkdirs() }
    try {
        ctx.contentResolver.openInputStream(uri)?.use { inp -> f.outputStream().use { inp.copyTo(it) } }
            ?: return null to "Foto konnte nicht geöffnet werden"
        if (f.length() == 0L) { f.delete(); return null to "Foto ist leer" }
        val aufnahme = runCatching {
            val e = androidx.exifinterface.media.ExifInterface(f.path)
            val t = e.getAttribute(androidx.exifinterface.media.ExifInterface.TAG_DATETIME_ORIGINAL)
                ?: e.getAttribute(androidx.exifinterface.media.ExifInterface.TAG_DATETIME)
            java.time.LocalDateTime.parse(t!!.trim(), DateTimeFormatter.ofPattern("yyyy:MM:dd HH:mm:ss"))
        }.getOrNull()
        if (aufnahme != null && aufnahme.isBefore(java.time.LocalDateTime.now().minusHours(GALERIE_MAX_STUNDEN))) {
            f.delete()
            return null to "Foto ist älter als $GALERIE_MAX_STUNDEN Stunden – bitte nur Fotos vom aktuellen Einsatz."
        }
        return f.path to null
    } catch (e: Exception) {
        f.delete()
        return null to "Foto konnte nicht übernommen werden: ${e.message}"
    }
}

@Composable
fun ObjektScreen(id: String, onBack: () -> Unit, onOtherObjekt: (String) -> Unit) {
    val ctx = LocalContext.current
    val o = App.objekte[id]
    val scope = rememberCoroutineScope()
    var text by rememberSaveable(id) { mutableStateOf("") }
    var wichtig by rememberSaveable(id) { mutableStateOf(false) }
    // Mehrere Arten auf einmal möglich (z. B. „Türen/Tore verschlossen“ + „Licht aus“) – landen als EIN Eintrag im Wachbuch
    var arten by rememberSaveable(id) { mutableStateOf(listOf<String>()) }
    val kategorie = arten.joinToString(", ")
    var photos by rememberSaveable(id) { mutableStateOf(listOf<String>()) }
    var leaveDlg by remember { mutableStateOf(false) }
    var kpDlg by remember { mutableStateOf(false) }
    var auftragDlg by remember { mutableStateOf(false) }   // „Fertig“, obwohl Ver-/Aufschließen noch offen ist
    var person by rememberSaveable(id) { mutableStateOf("") }
    var bearbeite by rememberSaveable(id) { mutableStateOf("") }   // ID des Eintrags, der gerade geändert wird
    var stand by remember { mutableIntStateOf(0) }                 // nach Speichern/Ändern Liste neu lesen
    var infoDlg by remember { mutableStateOf(false) }
    var dokDlg by remember { mutableStateOf(false) }
    var dokumente by remember(id) { mutableStateOf(App.dokLokal(id)) }
    LaunchedEffect(id) { dokumente = App.dokListe(id) }
    var adminDlg by remember { mutableStateOf(false) }
    var bsDlg by remember { mutableStateOf(false) }
    if (bsDlg) BesonderheitDialog(id) { bsDlg = false }
    var zeitenDlg by remember { mutableStateOf(false) }
    if (zeitenDlg) ZeitenDialog(id) { zeitenDlg = false }
    val personPflicht = arten.any { istPersonKategorie(it) }
    val fotoOk = arten.any { App.fotoErlaubt(it) }
    val offen = arten.isNotEmpty() || text.isNotBlank() || photos.isNotEmpty() || person.isNotBlank()
    val besuchNr = (App.session?.let { s -> (s.besuche[id] ?: 0) + (if (s.aktiverBesuch == id) 0 else 1) }) ?: 1
    val eintraege = remember(stand, besuchNr, App.session?.protokoll?.size) { App.besuchEintraege(id, besuchNr) }
    // Kontrollpunkt gilt als erfasst, wenn in diesem Besuch ein Scan mit seiner ID oder seinem Namen vorliegt
    val gescannteKps = eintraege.filter { it.optString("typ") == "kontrollpunkt" }.map { it.optString("kp") }.toSet()
    fun gescannt(k: Kp) = k.id in gescannteKps || (k.name.isNotBlank() && k.name in gescannteKps)
    fun leeren() { text = ""; wichtig = false; arten = emptyList(); photos = emptyList(); person = ""; bearbeite = "" }
    fun speichern(): Boolean {
        if (personPflicht && person.isBlank()) {
            Toast.makeText(ctx, "Bitte den Namen der angetroffenen Person eintragen.", Toast.LENGTH_LONG).show()
            return false
        }
        val alt = eintraege.firstOrNull { it.optString("id") == bearbeite }
        if (alt != null) {
            val a = arten; val k = kategorie; val e = text; val w = wichtig; val p = person
            scope.launch {
                App.eintragAendern(alt, k, a, e, w, p)
                stand++
            }
            Toast.makeText(ctx, "Änderung gespeichert – geht als Korrektur an die Leitstelle", Toast.LENGTH_SHORT).show()
            leeren()
            return true
        }
        App.merkeText(text)
        val inhalt = if (personPflicht) "Name: ${person.trim()}" + (if (text.isNotBlank()) " – ${text.trim()}" else "") else text.trim()
        App.addEvent("vorkommnis", objekt = id, text = inhalt, wichtig = wichtig,
            photos = photos.map { File(it) }, kategorie = kategorie,
            extra = mapOf("eingabe" to text.trim(), "arten" to arten.joinToString("|")) +
                (if (personPflicht) mapOf("person" to person.trim()) else emptyMap()))
        App.markVisited(id)
        stand++
        Toast.makeText(ctx, "Gespeichert – Einträge lassen sich bis „Fertig“ noch ändern", Toast.LENGTH_SHORT).show()
        leeren()
        return true
    }
    // Höchstdauer: gemessen ab dem Öffnen des Objekts; wer ohne Eintrag zurückgeht, hat nur nachgesehen.
    val beginnPrefs = remember { ctx.getSharedPreferences("besuchsbeginn", android.content.Context.MODE_PRIVATE) }
    val beginnKey = "${App.session?.einsatz}|$id|$besuchNr"
    // Gespeicherter Beginn gilt nur für den laufenden Besuch: Wer hier früher nur kurz nachgesehen hat, fängt neu an.
    val beginn = rememberSaveable(beginnKey) {
        beginnPrefs.getLong(beginnKey, 0L).takeIf { it > 0 && App.session?.aktiverBesuch == id }
            ?: System.currentTimeMillis().also { beginnPrefs.edit().putLong(beginnKey, it).apply() }
    }
    fun abschliessen() { beginnPrefs.edit().remove(beginnKey).apply(); App.beendeBesuch(); onBack() }
    fun fertig() {
        val max = o?.maxMinuten ?: 0
        val minuten = (System.currentTimeMillis() - beginn) / 60_000
        // Überschreitung: Fahrer merkt nichts, die Leitstelle bekommt nur einen markierten Eintrag
        // (mit eingetragener Wachkraft ist die lange Anwesenheit geplant)
        if (max > 0 && !beginnPrefs.getBoolean("w|$beginnKey", false) && App.session?.aktiverBesuch == id && minuten > max)
            App.addEvent("vorkommnis", objekt = id, kategorie = "Längere Verweildauer", wichtig = true,
                text = "$minuten statt max. $max Min. vor Ort")
        abschliessen()
    }
    BackHandler { if (offen) leaveDlg = true else fertig() }
    if (leaveDlg) {
        AlertDialog(
            onDismissRequest = { leaveDlg = false },
            title = { Text("Ungespeicherter Eintrag") },
            text = { Text("Der aktuelle Eintrag wurde noch nicht gespeichert.") },
            confirmButton = { TextButton(onClick = { leaveDlg = false; if (speichern()) fertig() }) { Text("Speichern & fertig") } },
            dismissButton = {
                Row {
                    TextButton(onClick = { leaveDlg = false }) { Text("Zurück zum Eintrag") }
                    TextButton(onClick = { leaveDlg = false; photos.forEach { File(it).delete() }; fertig() }) { Text("Verwerfen") }
                }
            },
        )
    }

    val scan = rememberLauncherForActivityResult(ScanContract()) { r ->
        r.contents?.let { txt ->
            val (oid, msg) = App.handleScan(txt)
            Toast.makeText(ctx, msg, Toast.LENGTH_LONG).show()
            if (oid != null && oid != id) onOtherObjekt(oid)
        }
    }
    // Hausverbote dieses Objekts: eigener Bildschirm, der angefangene Eintrag oben bleibt dabei erhalten
    var hvOffen by rememberSaveable(id) { mutableStateOf(false) }
    if (hvOffen) {
        HausverboteScreen(id, onBack = { hvOffen = false })
        return
    }

    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Objekt $id", style = MaterialTheme.typography.headlineSmall)
        Text(o?.name ?: App.session?.namen?.get(id) ?: "(eigene ID, nicht in der Objektliste)", style = MaterialTheme.typography.titleMedium)
        if (!o?.adresse.isNullOrBlank()) Text(o!!.adresse)
        val zeitenHeute = App.zeitenHeute(id)
        if (zeitenHeute != null) Text("🕒 Objektzeiten heute (geändert): $zeitenHeute Uhr", fontWeight = FontWeight.Bold,
            color = Color(0xFFB26A00))
        if (zeitenHeute == null) o?.fenster?.forEach { f ->
            val an = f.aktiv(java.time.LocalDateTime.now())
            Text("Besetzt: ${f.text()}" + (if (f.tage.isNotEmpty()) " (nur an bestimmten Tagen)" else "") + if (an) " – läuft gerade" else "",
                fontWeight = FontWeight.Bold, color = MaterialTheme.colorScheme.tertiary)
        }
        if (!o?.info.isNullOrBlank()) {
            Button(
                modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { infoDlg = true },
                colors = androidx.compose.material3.ButtonDefaults.buttonColors(containerColor = Color(0xFF2E4A7D)),
            ) { Text("ℹ Objekt-Info / Kurzanleitung") }
        }
        if (dokumente.isNotEmpty()) {
            Button(
                modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { dokDlg = true },
                colors = androidx.compose.material3.ButtonDefaults.buttonColors(containerColor = Color(0xFF2E4A7D)),
            ) { Text("📄 PDF-Unterlagen (${dokumente.size})") }
        }
        if (App.adminAktiv && o != null) {
            OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { adminDlg = true }) {
                Text("🛠 Objekt bearbeiten (Info, Verschließen)")
            }
        }
        // Ver-/Aufschließen nur, wenn DIESE Tour es mit 🔒/🔓 markiert hat (mit Tagesplan: nur an dessen Tagen)
        val auftraege = App.auftraege(o, id, besuchNr)
        val mitPlan = o != null && o.plan.isNotEmpty()
        if (mitPlan || auftraege.isNotEmpty()) {
            val heute = App.planHeute(o)
            val (kSoll, kMax) = App.kontrollenHeute(o)
            Card(
                Modifier.fillMaxWidth(),
                colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = Color(0xFF1F5D3A)),
            ) {
                Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(if (mitPlan) "📅 Heute zu tun" else "Bei diesem Besuch", fontWeight = FontWeight.Bold, color = Color.White)
                    auftraege.forEach { a ->
                        Text(buildAnnotatedString {
                            append(a.titel)
                            if (a.erledigt) withStyle(SpanStyle(color = Color(0xFF9BE89F), fontWeight = FontWeight.Bold)) { append("  ✓ erledigt") }
                            else append(if (a.hier) "  – bei diesem Besuch" else "  – noch offen")
                        }, color = Color.White, fontWeight = if (a.erledigt) FontWeight.Normal else FontWeight.Bold)
                    }
                    heute.filter { it.art == "W" }.forEach { e -> Text(e.titel, color = Color.White) }
                    if (kSoll > 0) Text("👁 Kontrollen heute: ${App.session?.besuche?.get(id) ?: 0} von " +
                        (if (kMax > kSoll) "$kSoll–$kMax" else "$kSoll") + " (alle Touren zusammen)", color = Color.White)
                    heute.filter { it.art == "K" && (it.proWoche || it.text.isNotEmpty()) }.forEach { e ->
                        Text(e.titel + if (e.proWoche) " (${e.anzahl}" + (if (e.max > e.anzahl) "–${e.max}" else "") + "× pro Woche)" else "",
                            color = Color.White)
                    }
                    if (App.heuteNichtVerschliessen(o, id)) Text("Heute NICHT verschließen – nur Kontrolle",
                        fontWeight = FontWeight.Bold, color = Color(0xFFFFE08A))
                    if (mitPlan && auftraege.isEmpty() && heute.none { it.art == "W" } && kSoll == 0)
                        Text("Für diese Tour: nur Kontrolle.", color = Color.White)
                }
            }
        }
        App.stoppInfo(id, besuchNr)?.let { info ->
            Card(Modifier.fillMaxWidth(), colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = Color(0xFFFFE08A))) {
                Column(Modifier.padding(12.dp)) {
                    Text("⚠ Info für diese Kontrolle", fontWeight = FontWeight.Bold, color = Color.Black)
                    Text(info, color = Color.Black)
                }
            }
        }
        if (!o?.hinweis.isNullOrBlank()) {
            Card(
                Modifier.fillMaxWidth(),
                colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
            ) {
                Column(Modifier.padding(12.dp)) {
                    Text("⚠ Hinweis der Leitstelle", fontWeight = FontWeight.Bold)
                    Text(o!!.hinweis)
                }
            }
        }
        App.besonderheitenFuer(id).forEach { b ->
            Card(Modifier.fillMaxWidth(), colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = Color(0xFFFFE08A))) {
                Column(Modifier.padding(12.dp)) {
                    Text("⚠ Besonderheit – gilt bis ${b.bisText()}", fontWeight = FontWeight.Bold, color = Color.Black)
                    Text(b.text, color = Color.Black)
                    Text((if (b.quelle == "App") "eingetragen von ${b.wer.ifBlank { "Streife" }}" else "von der Leitstelle") +
                        (if (b.offen) " · wird gesendet …" else ""), style = MaterialTheme.typography.bodySmall, color = Color.DarkGray)
                }
            }
        }
        if (o != null && (o.fenster.isNotEmpty() || o.plan.any { it.art == "W" })) {
            var wachkraftDlg by rememberSaveable { mutableStateOf(false) }
            Button(modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { wachkraftDlg = true }) {
                Text("👤 Wachkraft vor Ort eintragen")
            }
            val ctxW = LocalContext.current
            if (wachkraftDlg) WachkraftDialog(id, { wachkraftDlg = false }) {
                ctxW.getSharedPreferences("besuchsbeginn", android.content.Context.MODE_PRIVATE).edit()
                    .putBoolean("w|${App.session?.einsatz}|$id|$besuchNr", true).apply()
                stand++
            }
            OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { zeitenDlg = true }) {
                Text("🕒 Objektzeiten heute ändern", maxLines = 1, softWrap = false)
            }
        }
        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { bsDlg = true }) {
            Text("➕ Besonderheit eintragen (z. B. Fremdfirma vor Ort)", maxLines = 1, softWrap = false)
        }
        if (o?.hausverbote == true) {
            val n = App.hausverbote.count { it.objekt == id && !it.abgelaufen() }
            OutlinedButton(
                modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                onClick = { hvOffen = true },
            ) { Text("🚫 Hausverbote ($n) – ansehen / erteilen") }
        }
        App.session?.let { sess ->
            val geplant = sess.objekte.count { it == id }
            if (geplant > 1) {
                Text("In dieser Tour $geplant× geplant – bisher ${sess.besuche[id] ?: 0}× besucht", fontWeight = FontWeight.Bold)
            }
        }
        if (o != null && o.kps.any { it.heuteFaellig() }) {
            val faellig = o.kps.filter { it.heuteFaellig() }
            Text("Kontrollpunkte heute (${faellig.count { gescannt(it) }} von ${faellig.size})", fontWeight = FontWeight.Bold)
            faellig.forEach { kp ->
                val ok = gescannt(kp)
                Text((if (ok) "✓  " else "○  ") + kp.name.ifBlank { kp.id },
                    color = if (ok) Color(0xFF2E7D32) else MaterialTheme.colorScheme.onSurfaceVariant,
                    fontWeight = if (ok) FontWeight.Bold else FontWeight.Normal)
            }
        }
        StatusLine()
        Button(
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            onClick = {
                scan.launch(
                    ScanOptions().setPrompt("Kontrollpunkt-QR-Code scannen").setBeepEnabled(true)
                        .setOrientationLocked(false).setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                        .setCaptureActivity(QrScanActivity::class.java)
                )
            },
        ) { Text("QR-Kontrollpunkt scannen") }

        if (bearbeite.isNotEmpty()) Card(
            Modifier.fillMaxWidth(),
            colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
        ) { Text("✏ Eintrag wird geändert – unten „Änderung speichern“", Modifier.padding(12.dp), fontWeight = FontWeight.Bold) }
        ArtenPicker("Art des Vorkommnisses (mehrere möglich)", arten) { neu ->
            arten = neu
            wichtig = neu.any { k -> App.kategorien.firstOrNull { it.first == k }?.second ?: false }
            // keine Art mit Foto mehr gewählt: schon gemachte Fotos verwerfen
            if (neu.none { App.fotoErlaubt(it) } && photos.isNotEmpty()) { photos.forEach { File(it).delete() }; photos = emptyList() }
        }
        // Aus Versehen eine Art angetippt: Eingabe verwerfen und zurück zur normalen Kontrolle
        var verwerfenDlg by remember { mutableStateOf(false) }
        fun verwerfen() {
            photos.forEach { File(it).delete() }
            leeren()
            Toast.makeText(ctx, "Eingabe verworfen", Toast.LENGTH_SHORT).show()
        }
        if (offen) {
            OutlinedButton(
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
                onClick = { if (text.isNotBlank() || photos.isNotEmpty() || person.isNotBlank()) verwerfenDlg = true else verwerfen() },
            ) { Text(if (bearbeite.isNotEmpty()) "✖ Ändern abbrechen" else "✖ Doch kein Vorkommnis",
                textAlign = androidx.compose.ui.text.style.TextAlign.Center) }
        }
        if (verwerfenDlg) {
            AlertDialog(
                onDismissRequest = { verwerfenDlg = false },
                title = { Text("Eingabe verwerfen?") },
                text = { Text("Art, Text" + (if (photos.isNotEmpty()) " und ${photos.size} Foto(s)" else "") + " werden gelöscht.") },
                confirmButton = { TextButton(onClick = { verwerfenDlg = false; verwerfen() }) { Text("Verwerfen") } },
                dismissButton = { TextButton(onClick = { verwerfenDlg = false }) { Text("Zurück") } },
            )
        }
        if (personPflicht) {
            Card(
                Modifier.fillMaxWidth(),
                colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
            ) {
                Text("Ist die Person nicht bekannt: Ausweis zeigen lassen!", Modifier.padding(12.dp), fontWeight = FontWeight.Bold)
            }
            OutlinedTextField(
                value = person, onValueChange = { person = it }, label = { Text("Name der Person (Pflicht)") },
                modifier = Modifier.fillMaxWidth(), singleLine = true, isError = person.isBlank(),
            )
        }
        TextMitVorschlag(text, { text = it }, "Vorkommnis / Bemerkung")
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = wichtig, onCheckedChange = { wichtig = it })
            Text("Wichtig – Leitstelle benachrichtigen, Kunde wird informiert")
        }
        if (bearbeite.isNotEmpty()) {
            Text("Fotos bleiben beim Ändern wie gespeichert.", style = MaterialTheme.typography.bodySmall)
        } else if (!fotoOk) {
            Text(if (arten.isEmpty()) "Fotos erst nach Wahl der Art möglich." else "Bei dieser Art sind keine Fotos vorgesehen.",
                style = MaterialTheme.typography.bodySmall)
        } else {
            FotoKnoepfe { photos = photos + it }
            if (photos.isNotEmpty()) {
                TextButton(onClick = { photos.forEach { File(it).delete() }; photos = emptyList() }) {
                    Text("Fotos verwerfen")
                }
            }
        }
        if (photos.isNotEmpty()) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) { photos.forEach { Thumb(it) } }
            Text("${photos.size} Foto(s)", style = MaterialTheme.typography.bodySmall)
        }
        Button(
            enabled = offen && !(personPflicht && person.isBlank()),
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            onClick = { speichern() },
        ) { Text(if (bearbeite.isNotEmpty()) "Änderung speichern" else "Vorkommnis speichern") }
        if (eintraege.any { it.optString("typ") != "kontrollpunkt" }) {
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text("Bisher in diesem Besuch eingetragen (${eintraege.size})", fontWeight = FontWeight.Bold)
                    eintraege.forEachIndexed { i, e ->
                        Text("${i + 1}. " + App.zeileVon(e) + if (e.has("ersetzt")) "  (geändert)" else "")
                        if (e.optString("typ") == "vorkommnis" && e.optString("nachtrag").isEmpty() && bearbeite != e.optString("id")) {
                            TextButton(onClick = {
                                if (offen) {
                                    Toast.makeText(ctx, "Bitte erst den angefangenen Eintrag speichern oder verwerfen.", Toast.LENGTH_LONG).show()
                                    return@TextButton
                                }
                                val alleArten = App.kategorien.map { it.first }
                                arten = e.optString("arten").split("|").filter { it.isNotBlank() }.ifEmpty {
                                    listOf(e.optString("kategorie")).filter { it in alleArten }
                                }
                                text = if (e.has("eingabe")) e.optString("eingabe") else e.optString("text")
                                person = e.optString("person")
                                wichtig = e.optBoolean("wichtig")
                                photos = emptyList()
                                bearbeite = e.optString("id")
                            }) { Text("✏ Ändern") }
                        }
                    }
                }
            }
        } else {
            Button(
                modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
                colors = androidx.compose.material3.ButtonDefaults.buttonColors(containerColor = KNOPF_GRUEN, contentColor = Color.White),
                onClick = {
                    App.addEvent("kontrolle", objekt = id, text = "Kontrolle ohne Besonderheiten")
                    App.markVisited(id)
                    stand++
                    // Steht noch Verschließen/Aufschließen an, bleibt das Objekt offen, damit man es eintragen kann
                    if (auftraege.any { !it.erledigt }) {
                        Toast.makeText(ctx, "Kontrolle eingetragen – bitte noch Ver-/Aufschließen eintragen", Toast.LENGTH_LONG).show()
                    } else {
                        Toast.makeText(ctx, "Kontrolle eingetragen", Toast.LENGTH_SHORT).show()
                        fertig()
                    }
                },
            ) { Text("✓  Kontrolle ohne Besonderheiten", fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleMedium) }
        }
        auftraege.filter { !it.erledigt }.forEach { a ->
            val auf = a.art == "auf"
            Button(
                modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
                onClick = {
                    App.auftragEintragen(id, a)
                    stand++
                    Toast.makeText(ctx, if (auf) "Aufschließen eingetragen" else "Verschluss eingetragen", Toast.LENGTH_SHORT).show()
                },
            ) { Text(if (auf) "🔓 Objekt aufgeschlossen – eintragen" else "🔒 Objekt verschlossen – eintragen") }
        }
        Button(
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp),
            colors = androidx.compose.material3.ButtonDefaults.buttonColors(containerColor = KNOPF_BLAU, contentColor = Color.White),
            onClick = {
                when {
                    offen -> leaveDlg = true
                    o != null && o.kps.any { it.heuteFaellig() && !gescannt(it) } -> kpDlg = true
                    auftraege.any { !it.erledigt } -> auftragDlg = true
                    else -> fertig()
                }
            },
        ) { Text("🏁  Fertig – Objekt abgeschlossen", fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleMedium) }
    }
    if (kpDlg && o != null) {
        AlertDialog(
            onDismissRequest = { kpDlg = false },
            title = { Text("Kontrollpunkte nicht gescannt") },
            text = {
                Column {
                    o.kps.filter { it.heuteFaellig() }.forEach { kp ->
                        val ok = gescannt(kp)
                        Text((if (ok) "✓  " else "✗  ") + kp.name.ifBlank { kp.id }, fontWeight = FontWeight.Bold,
                            color = if (ok) Color(0xFF2E7D32) else Color(0xFFC00000))
                    }
                }
            },
            confirmButton = { TextButton(onClick = {
                kpDlg = false
                if (App.auftraege(o, id, besuchNr).any { !it.erledigt }) auftragDlg = true else fertig()
            }) { Text("Trotzdem abschließen") } },
            dismissButton = { TextButton(onClick = { kpDlg = false }) { Text("Zurück") } },
        )
    }
    if (auftragDlg) {
        val offeneArten = App.auftraege(o, id, besuchNr).filter { !it.erledigt }
        AlertDialog(
            onDismissRequest = { auftragDlg = false },
            title = { Text(if (offeneArten.all { it.art == "auf" }) "🔓 Aufschließen noch nicht eingetragen" else "🔒 Verschließen noch nicht eingetragen") },
            text = { Text("Dieses Objekt soll in dieser Tour " + offeneArten.joinToString(" und ") {
                if (it.art == "auf") "aufgeschlossen" else "verschlossen" } + " werden. Trotzdem abschließen?") },
            confirmButton = { TextButton(onClick = { auftragDlg = false; fertig() }) { Text("Trotzdem abschließen") } },
            dismissButton = { TextButton(onClick = { auftragDlg = false }) { Text("Zurück") } },
        )
    }
    if (infoDlg && o != null) {
        AlertDialog(
            onDismissRequest = { infoDlg = false },
            title = { Text("ℹ Objekt-Info $id") },
            text = {
                androidx.compose.foundation.text.selection.SelectionContainer {
                    Text(o.info, Modifier.verticalScroll(rememberScrollState()), style = MaterialTheme.typography.bodyLarge)
                }
            },
            confirmButton = { TextButton(onClick = { infoDlg = false }) { Text("Schließen") } },
        )
    }
    if (dokDlg) {
        AlertDialog(
            onDismissRequest = { dokDlg = false },
            title = { Text("📄 PDF-Unterlagen $id") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    dokumente.forEach { n ->
                        TextButton(onClick = {
                            scope.launch {
                                val f = App.dokDatei(id, n)
                                if (f == null) {
                                    Toast.makeText(ctx, "„$n“ ist gerade nicht verfügbar (kein Netz und noch nicht geladen).", Toast.LENGTH_LONG).show()
                                } else {
                                    val uri = FileProvider.getUriForFile(ctx, ctx.packageName + ".fileprovider", f)
                                    val i = android.content.Intent(android.content.Intent.ACTION_VIEW).setDataAndType(uri, "application/pdf")
                                        .addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION or android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
                                    try { ctx.startActivity(i) } catch (_: android.content.ActivityNotFoundException) {
                                        Toast.makeText(ctx, "Keine App zum Anzeigen von PDFs gefunden.", Toast.LENGTH_LONG).show()
                                    }
                                }
                            }
                        }) { Text(n.removeSuffix(".pdf").removeSuffix(".PDF")) }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { dokDlg = false }) { Text("Schließen") } },
        )
    }
    if (adminDlg && o != null) AdminObjektDialog(o) { adminDlg = false }
}

/** Mehrfachauswahl der Vorkommnis-Arten. Wichtige Arten sind mit ❗ gekennzeichnet. */
@Composable
fun ArtenPicker(label: String, value: List<String>, onChange: (List<String>) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box(Modifier.fillMaxWidth()) {
        OutlinedTextField(
            value = value.joinToString(", ").ifEmpty { "–" }, onValueChange = {}, readOnly = true,
            label = { Text(label) }, modifier = Modifier.fillMaxWidth(), trailingIcon = { Text("▾") },
        )
        Box(Modifier.matchParentSize().clickable { open = true })
    }
    if (open) {
        AlertDialog(
            onDismissRequest = { open = false },
            title = { Text("Art(en) wählen") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    Text("Mehrere ankreuzen ist möglich – sie landen zusammen in einem Eintrag.", style = MaterialTheme.typography.bodySmall)
                    App.kategorien.forEach { (k, w) ->
                        Row(
                            Modifier.fillMaxWidth().clickable { onChange(if (k in value) value - k else value + k) },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Checkbox(checked = k in value, onCheckedChange = null)
                            Text((if (w) "❗ " else "") + k, Modifier.padding(start = 8.dp, top = 10.dp, bottom = 10.dp))
                        }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { open = false }) { Text("Fertig") } },
            dismissButton = { TextButton(onClick = { onChange(emptyList()); open = false }) { Text("Keine") } },
        )
    }
}

/** Administrator: Objekt-Info und Verschließ-Zeiten (Tagesplan) eines Objekts ändern – gilt dauerhaft, auch in der Leitstelle. */
@Composable
fun AdminObjektDialog(o: Objekt, onDone: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val tageNamen = listOf("Mo", "Di", "Mi", "Do", "Fr", "Sa", "So")
    var info by remember { mutableStateOf(o.info) }
    var zeiten by remember { mutableStateOf(o.plan.filter { it.art == "zu" && it.einfach }.map { it.zeit to it.tage }) }
    var neuZeit by remember { mutableStateOf("") }
    var neuTage by remember { mutableStateOf(setOf<Int>()) }
    var busy by remember { mutableStateOf(false) }
    val sonderZu = o.plan.any { it.art == "zu" && !it.einfach }
    fun tageText(t: List<Int>) = if (t.isEmpty()) "täglich" else t.sorted().joinToString(",") { tageNamen[it - 1] }
    AlertDialog(
        onDismissRequest = { if (!busy) onDone() },
        title = { Text("🛠 ${o.id} ${o.name}") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Objekt-Info / Kurzanleitung", fontWeight = FontWeight.Bold)
                OutlinedTextField(info, { info = it }, label = { Text("z. B. PIN Alarmanlage, Bedienung, Schlüssel") },
                    modifier = Modifier.fillMaxWidth(), minLines = 3)
                Text("🔒 Verschließen (Tagesplan)", fontWeight = FontWeight.Bold)
                if (zeiten.isEmpty()) Text("Keine Verschließ-Zeit eingetragen.", style = MaterialTheme.typography.bodySmall)
                zeiten.forEachIndexed { i, (z, t) ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text((z.ifEmpty { "ohne Uhrzeit" }) + " – " + tageText(t), Modifier.weight(1f))
                        TextButton(onClick = { zeiten = zeiten.filterIndexed { n, _ -> n != i } }) { Text("Entfernen") }
                    }
                }
                OutlinedTextField(neuZeit, { neuZeit = it.filter { c -> c.isDigit() || c == ':' }.take(5) },
                    label = { Text("Neue Uhrzeit (z. B. 22:00)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                Text("Tage (keiner angekreuzt = täglich):", style = MaterialTheme.typography.bodySmall)
                Row(Modifier.horizontalScroll(rememberScrollState())) {
                    tageNamen.forEachIndexed { i, n ->
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            Checkbox(checked = (i + 1) in neuTage, onCheckedChange = { c -> neuTage = if (c) neuTage + (i + 1) else neuTage - (i + 1) })
                            Text(n, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
                val zeitOk = Regex("([01]?\\d|2[0-3]):[0-5]\\d").matches(neuZeit)
                OutlinedButton(enabled = zeitOk, modifier = Modifier.fillMaxWidth(), onClick = {
                    zeiten = zeiten + (neuZeit.padStart(5, '0') to neuTage.sorted()); neuZeit = ""; neuTage = emptySet()
                }) { Text("+ Verschließ-Zeit hinzufügen") }
                if (sonderZu) Text("Weitere Verschließ-Einträge mit Datum, Saison, Monaten oder Text bleiben unverändert – " +
                    "die bitte in der Leitstelle ändern.", style = MaterialTheme.typography.bodySmall)
                Text("Welche Tour verschließt (🔒), wird in der Leitstelle festgelegt.", style = MaterialTheme.typography.bodySmall)
                if (busy) Text("Speichere …")
            }
        },
        confirmButton = {
            TextButton(enabled = !busy, onClick = {
                busy = true
                scope.launch {
                    val e1 = if (info.trim() != o.info.trim()) App.objektInfoSpeichern(o.id, info) else null
                    val alt = o.plan.filter { it.art == "zu" && it.einfach }.map { it.zeit to it.tage }
                    val e2 = if (e1 == null && zeiten != alt) App.verschliessenSpeichern(o.id, zeiten) else null
                    busy = false
                    Toast.makeText(ctx, e1 ?: e2 ?: "Gespeichert – gilt für alle Handys und die Leitstelle", Toast.LENGTH_LONG).show()
                    if (e1 == null && e2 == null) onDone()
                }
            }) { Text("Speichern") }
        },
        dismissButton = { TextButton(enabled = !busy, onClick = onDone) { Text("Abbrechen") } },
    )
}

// ---------------------------------------------------------------------- Hausverbote
@Composable
fun HvBild(file: File, groesse: Int, onClick: () -> Unit) {
    val bm = remember(file.path, file.lastModified()) {
        BitmapFactory.decodeFile(file.path, BitmapFactory.Options().apply { inSampleSize = 4 })
    }
    if (bm != null) {
        Image(bm.asImageBitmap(), contentDescription = "Foto", contentScale = ContentScale.Crop,
            modifier = Modifier.size(groesse.dp).clickable { onClick() })
    }
}

/** Foto groß anzeigen (antippen oder Zurück = schließen). */
@Composable
fun FotoGross(file: File, onClose: () -> Unit) {
    BackHandler { onClose() }
    val bm = remember(file.path) { BitmapFactory.decodeFile(file.path, BitmapFactory.Options().apply { inSampleSize = 1 }) }
    Box(Modifier.fillMaxSize().background(Color.Black).clickable { onClose() }, contentAlignment = Alignment.Center) {
        if (bm != null) Image(bm.asImageBitmap(), contentDescription = "Foto", contentScale = ContentScale.Fit, modifier = Modifier.fillMaxSize())
        else Text("Foto nicht vorhanden", color = Color.White)
    }
}

@Composable
fun HausverboteScreen(oid: String, onBack: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var neu by rememberSaveable { mutableStateOf(false) }
    var bearbeiten by rememberSaveable { mutableStateOf<String?>(null) }  // id des Eintrags
    var gross by remember { mutableStateOf<File?>(null) }
    var laedt by remember { mutableStateOf(false) }
    var aufheben by remember { mutableStateOf<Hausverbot?>(null) }
    var busy by remember { mutableStateOf(false) }
    LaunchedEffect(oid) {
        laedt = true
        if (!App.hvAktualisieren()) Toast.makeText(ctx, "Offline – zuletzt geladene Hausverbote werden angezeigt", Toast.LENGTH_SHORT).show()
        laedt = false
    }
    BackHandler { onBack() }
    val g = gross
    if (g != null) {
        FotoGross(g) { gross = null }
        return
    }
    if (neu) {
        HausverbotForm(oid, null) { neu = false }
        return
    }
    val inArbeit = App.hausverbote.firstOrNull { it.id == bearbeiten }
    if (inArbeit != null) {
        HausverbotForm(oid, inArbeit) { bearbeiten = null }
        return
    }
    val liste = App.hausverbote.filter { it.objekt == oid && !it.abgelaufen() }
    aufheben?.let { h ->
        AlertDialog(
            onDismissRequest = { aufheben = null },
            title = { Text("Hausverbot aufheben?") },
            text = { Text("Eintrag und Fotos werden endgültig gelöscht – auf allen Handys und in der Leitstelle.") },
            confirmButton = {
                TextButton(enabled = !busy, onClick = {
                    busy = true
                    scope.launch {
                        val err = App.hvAufheben(h)
                        busy = false
                        aufheben = null
                        Toast.makeText(ctx, err ?: "Hausverbot aufgehoben", Toast.LENGTH_LONG).show()
                    }
                }) { Text("Aufheben") }
            },
            dismissButton = { TextButton(onClick = { aufheben = null }) { Text("Abbrechen") } },
        )
    }
    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("🚫 Hausverbote", style = MaterialTheme.typography.headlineSmall)
        Text("Objekt $oid – " + (App.objekte[oid]?.name ?: ""), style = MaterialTheme.typography.titleMedium)
        Text(if (laedt) "Wird aktualisiert …" else if (liste.isEmpty()) "Zurzeit kein gültiges Hausverbot." else "${liste.size} gültige(s) Hausverbot(e)")
        Button(modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { neu = true }) { Text("＋ Hausverbot erteilen") }
        liste.forEach { h ->
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(h.name.ifBlank { "Name unbekannt" }, fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleMedium)
                    Text("Hausverbot bis einschließlich ${h.bisText()}", color = MaterialTheme.colorScheme.tertiary, fontWeight = FontWeight.Bold)
                    if (h.beschreibung.isNotBlank()) Text(h.beschreibung)
                    if (h.grund.isNotBlank()) Text("Grund: ${h.grund}")
                    val am = runCatching { java.time.OffsetDateTime.parse(h.erstellt).format(DateTimeFormatter.ofPattern("dd.MM.yyyy")) }
                        .getOrDefault(h.erstellt.take(10))
                    Text("Eingetragen" + (if (h.von.isNotBlank()) " von ${h.von}" else "") + (if (am.isNotBlank()) " am $am" else ""),
                        style = MaterialTheme.typography.bodySmall)
                    if (h.offen) Text("⏳ Noch nicht gesendet – geht automatisch raus, sobald Internet da ist.",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.tertiary)
                    val fotos = h.fotos.mapNotNull { App.hvFoto(it) }
                    if (fotos.isNotEmpty()) {
                        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            fotos.forEach { f -> HvBild(f, 110) { gross = f } }
                        }
                        Text("Foto antippen = groß anzeigen", style = MaterialTheme.typography.bodySmall)
                    } else if (h.fotos.isNotEmpty()) Text("Fotos werden geladen (Internet nötig) …", style = MaterialTheme.typography.bodySmall)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = {
                            if (h.offen) Toast.makeText(ctx, "Erst senden lassen (Internet), dann ändern.", Toast.LENGTH_LONG).show()
                            else bearbeiten = h.id
                        }) { Text("Ändern / verlängern") }
                        TextButton(onClick = { aufheben = h }) { Text("Aufheben") }
                    }
                }
            }
        }
        Text("Nach Ablauf werden Eintrag und Fotos automatisch gelöscht. Ins Wachbuch kommt nur „Hausverbot erteilt“ mit Datum und Grund – ohne Name und Fotos.",
            style = MaterialTheme.typography.bodySmall)
        OutlinedButton(modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), onClick = onBack) { Text("Zurück zum Objekt") }
    }
}

/** Hausverbot erteilen (h == null) oder ändern / verlängern. */
@Composable
fun HausverbotForm(oid: String, h: Hausverbot?, onDone: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val fmt = DateTimeFormatter.ofPattern("dd.MM.yyyy")
    var name by rememberSaveable { mutableStateOf(h?.name ?: "") }
    var beschreibung by rememberSaveable { mutableStateOf(h?.beschreibung ?: "") }
    var grund by rememberSaveable { mutableStateOf(h?.grund ?: "") }
    var bis by rememberSaveable { mutableStateOf(h?.bisDatum()?.format(fmt) ?: "") }
    var photos by rememberSaveable { mutableStateOf(listOf<String>()) }
    var busy by remember { mutableStateOf(false) }
    var gross by remember { mutableStateOf<File?>(null) }
    fun abbrechen() { photos.forEach { File(it).delete() }; onDone() }
    BackHandler { if (gross != null) gross = null else abbrechen() }
    val g = gross
    if (g != null) {
        FotoGross(g) { gross = null }
        return
    }
    val datum =runCatching { LocalDate.parse(bis.trim(), DateTimeFormatter.ofPattern("d.M.yyyy")) }.getOrNull()
    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text(if (h == null) "🚫 Hausverbot erteilen" else "Hausverbot ändern / verlängern", style = MaterialTheme.typography.headlineSmall)
        Text("Objekt $oid – " + (App.objekte[oid]?.name ?: ""), style = MaterialTheme.typography.titleMedium)
        if (h == null) {
            Card(
                Modifier.fillMaxWidth(),
                colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
            ) {
                Text("Person auf das Hausverbot und die Dauer hinweisen. Wenn möglich Ausweis und Gesicht fotografieren.",
                    Modifier.padding(12.dp), fontWeight = FontWeight.Bold)
            }
        }
        OutlinedTextField(value = name, onValueChange = { name = it }, label = { Text("Name (falls bekannt)") },
            modifier = Modifier.fillMaxWidth(), singleLine = true)
        OutlinedTextField(value = beschreibung, onValueChange = { beschreibung = it }, label = { Text("Aussehen / Merkmale (Größe, Haare, Kleidung …)") },
            modifier = Modifier.fillMaxWidth(), minLines = 2)
        OutlinedTextField(value = grund, onValueChange = { grund = it }, label = { Text("Grund (kommt ins Wachbuch)") },
            modifier = Modifier.fillMaxWidth())
        Text("Gültig bis:", fontWeight = FontWeight.Bold)
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            listOf("1 Monat" to 1L, "3 Monate" to 3L, "6 Monate" to 6L, "1 Jahr" to 12L, "2 Jahre" to 24L).forEach { (t, m) ->
                OutlinedButton(onClick = { bis = LocalDate.now().plusMonths(m).format(fmt) }) { Text(t) }
            }
        }
        OutlinedTextField(value = bis, onValueChange = { bis = it }, label = { Text("Gültig bis einschließlich (TT.MM.JJJJ)") },
            modifier = Modifier.fillMaxWidth(), singleLine = true, isError = datum == null || datum.isBefore(LocalDate.now()))
        FotoKnoepfe { photos = photos + it }
        if (photos.isNotEmpty()) TextButton(onClick = { photos.forEach { File(it).delete() }; photos = emptyList() }) { Text("Fotos verwerfen") }
        if (photos.isNotEmpty()) {
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                photos.forEach { p -> HvBild(File(p), 90) { gross = File(p) } }
            }
            Text("${photos.size} neue(s) Foto(s)", style = MaterialTheme.typography.bodySmall)
        }
        if (h != null && h.fotos.isNotEmpty()) Text("${h.fotos.size} vorhandene(s) Foto(s) bleiben erhalten.", style = MaterialTheme.typography.bodySmall)
        Button(
            enabled = !busy && datum != null && !datum.isBefore(LocalDate.now()),
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            onClick = {
                val d = datum
                if (d != null && h == null) {
                    App.hvErteilen(oid, name, beschreibung, grund, d, photos.map { File(it) })
                    Toast.makeText(ctx, "Hausverbot gespeichert – Wachbuch-Eintrag ohne Name", Toast.LENGTH_LONG).show()
                    onDone()
                } else if (d != null && h != null) {
                    busy = true
                    scope.launch {
                        val err = App.hvAendern(h, name, beschreibung, grund, d, photos.map { File(it) })
                        busy = false
                        Toast.makeText(ctx, err ?: "Hausverbot geändert", Toast.LENGTH_LONG).show()
                        if (err == null) onDone()
                    }
                }
            },
        ) { Text(if (busy) "Wird gespeichert …" else "Speichern") }
        OutlinedButton(modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), onClick = { abbrechen() }) { Text("Abbrechen") }
    }
}

/** Abgeschlossene Kontrolle: nur ansehen, Änderungen nur als Nachtrag. */
@Composable
fun AnsichtScreen(id: String, nr: Int, onBack: () -> Unit) {
    val ctx = LocalContext.current
    val o = App.objekte[id]
    var nachtrag by rememberSaveable(id, nr) { mutableStateOf("") }
    var wichtig by rememberSaveable(id, nr) { mutableStateOf(false) }
    var leaveDlg by remember { mutableStateOf(false) }
    val eintraege = App.protokoll(id, nr)
    BackHandler { if (nachtrag.isNotBlank()) leaveDlg = true else onBack() }
    if (leaveDlg) {
        AlertDialog(
            onDismissRequest = { leaveDlg = false },
            title = { Text("Nachtrag nicht gespeichert") },
            text = { Text("Der Nachtrag wurde noch nicht gespeichert.") },
            confirmButton = { TextButton(onClick = { leaveDlg = false }) { Text("Zurück zum Nachtrag") } },
            dismissButton = { TextButton(onClick = { leaveDlg = false; onBack() }) { Text("Verwerfen") } },
        )
    }
    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text("Objekt $id", style = MaterialTheme.typography.headlineSmall)
        Text(o?.name ?: App.session?.namen?.get(id) ?: "", style = MaterialTheme.typography.titleMedium)
        Card(
            Modifier.fillMaxWidth(),
            colors = androidx.compose.material3.CardDefaults.cardColors(containerColor = Color(0xFF1F5D3A)),
        ) {
            Text("✓ Kontrolle abgeschlossen" + (if ((App.session?.objekte?.count { it == id } ?: 1) > 1) " (Stopp $nr)" else "") +
                " – nur noch ansehen. Änderungen bitte als Nachtrag eintragen.",
                Modifier.padding(12.dp), color = Color.White, fontWeight = FontWeight.Bold)
        }
        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text("Eingetragen", fontWeight = FontWeight.Bold)
                if (eintraege.isEmpty()) Text("Keine Einträge auf diesem Gerät gespeichert.", style = MaterialTheme.typography.bodySmall)
                eintraege.forEach { (zeit, txt) -> Text("$zeit  $txt") }
            }
        }
        TextMitVorschlag(nachtrag, { nachtrag = it }, "Nachtrag")
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = wichtig, onCheckedChange = { wichtig = it })
            Text("Wichtig – Leitstelle benachrichtigen")
        }
        Button(
            enabled = nachtrag.isNotBlank(),
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp),
            onClick = {
                App.nachtragEintragen(id, nr, nachtrag, wichtig)
                nachtrag = ""; wichtig = false
                Toast.makeText(ctx, "Nachtrag gespeichert", Toast.LENGTH_SHORT).show()
            },
        ) { Text("Nachtrag speichern") }
        OutlinedButton(modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = { if (nachtrag.isNotBlank()) leaveDlg = true else onBack() }) {
            Text("Zurück zur Tour")
        }
    }
}

@Composable
fun AddObjektDialog(onDismiss: () -> Unit, onAdd: (String, String, String) -> Unit) {
    val gruende = listOf("Alarmfahrt", "Übernahme von Kollege", "Sonstiges")
    var q by remember { mutableStateOf("") }
    var grund by remember { mutableStateOf(gruende[0]) }
    var name by remember { mutableStateOf("") }
    val treffer = App.objekte.values.filter {
        q.isNotBlank() && (it.id.contains(q.trim(), true) || it.name.contains(q.trim(), true))
    }.sortedBy { it.id }.take(6)
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Objekt hinzufügen") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Picker("Grund", grund, gruende) { grund = it }
                OutlinedTextField(q, { q = it }, label = { Text("Objekt-ID eingeben oder suchen") },
                    modifier = Modifier.fillMaxWidth(), singleLine = true)
                treffer.forEach { o ->
                    Card(Modifier.fillMaxWidth().clickable { onAdd(o.id, grund, "") }) {
                        Column(Modifier.padding(10.dp)) {
                            Text(o.id, fontWeight = FontWeight.Bold)
                            Text(o.name)
                        }
                    }
                }
                if (q.isNotBlank() && App.objekte.keys.none { it.equals(q.trim(), true) }) {
                    OutlinedTextField(name, { name = it }, label = { Text("Name/Adresse (nur bei eigener ID)") },
                        modifier = Modifier.fillMaxWidth(), singleLine = true)
                    Button(modifier = Modifier.fillMaxWidth(), onClick = { onAdd(q, grund, name) }) {
                        Text("Eigene ID verwenden: ${q.trim()}")
                    }
                }
            }
        },
        confirmButton = {},
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}



@Composable
fun PasswordDialog(onDismiss: () -> Unit, onOk: () -> Unit) {
    var pw by remember { mutableStateOf("") }
    var wrong by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Einstellungen") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(pw, { pw = it; wrong = false }, label = { Text("Passwort") }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                if (wrong) Text("Falsches Passwort", color = MaterialTheme.colorScheme.error)
            }
        },
        confirmButton = {
            TextButton(onClick = { if (sha256Hex(pw) == App.settingsHash) onOk() else wrong = true }) { Text("OK") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}


@Composable
fun AdminLoginDialog(onDismiss: () -> Unit, onOk: () -> Unit) {
    var pw by remember { mutableStateOf("") }
    var err by remember { mutableStateOf<String?>(null) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Administrator") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(pw, { pw = it; err = null }, label = { Text("Admin-Passwort") }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                err?.let { Text(it, color = MaterialTheme.colorScheme.error) }
            }
        },
        confirmButton = { TextButton(onClick = { val e = App.adminLogin(pw); if (e == null) onOk() else err = e }) { Text("OK") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}

/** Administrator: Objekte aus Touren nehmen / übergeben / hinzufügen und Touren neu zuweisen – wirkt auch auf laufende Touren. */
@Composable
fun AdminScreen(onBack: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var remove by remember { mutableStateOf<Pair<Tour, String>?>(null) }
    var add by remember { mutableStateOf<Tour?>(null) }
    var assign by remember { mutableStateOf<Tour?>(null) }
    var neueTour by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var vorgaben by remember { mutableStateOf(false) }
    var durchsageDlg by remember { mutableStateOf(false) }
    if (vorgaben) {
        BackHandler { vorgaben = false }
        VorgabenScreen(onBack = { vorgaben = false })
        return
    }
    LaunchedEffect(Unit) {
        while (true) {
            App.ladeFahrerStatus()
            App.ladeDurchsagenStand()
            delay(30_000)
        }
    }
    fun run(typ: String, t: Tour, oid: String = "", nach: String = "", fahrer: String = "", name: String = "") {
        busy = true
        scope.launch {
            val e = App.sendeBefehl(typ, t.id, oid, nach, fahrer, name)
            busy = false
            Toast.makeText(ctx, e ?: "Gesendet – die anderen Handys übernehmen es beim nächsten Abgleich.", Toast.LENGTH_LONG).show()
        }
    }
    Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        // Überschrift und Zurück-Button je in eigener Zeile über die volle Breite: so kann der Button auf schmalen
        // Handys / bei großer Schrift nicht mehr zusammengedrückt werden (war hochkant und ohne lesbare Beschriftung).
        Text("🛠 Administrator", style = MaterialTheme.typography.headlineSmall, maxLines = 1,
            overflow = androidx.compose.ui.text.style.TextOverflow.Ellipsis)
        Button(onClick = onBack, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) {
            Text("← Zurück", maxLines = 1, softWrap = false)
        }
        Text("Änderungen gelten für heute/Nacht (20 Std) und wirken auch auf bereits laufende Touren. Erledigte Stopps werden nie entfernt.",
            style = MaterialTheme.typography.bodySmall)
        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { scope.launch { App.refresh(); App.ladeFahrerStatus() } }) {
            Text("Aktualisieren", maxLines = 1, softWrap = false)
        }
        Button(modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), onClick = { durchsageDlg = true }) {
            Text("📢 Durchsage an Streifen senden", maxLines = 2)
        }
        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { vorgaben = true }) {
            Text("📋 Vorgaben: Vorkommnis-Arten & Textbausteine", maxLines = 2)
        }
        Text("Objekt-Info und Verschließ-Zeiten: im jeweiligen Objekt über „🛠 Objekt bearbeiten“.", style = MaterialTheme.typography.bodySmall)
        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { App.adminAbmelden(); onBack() }) {
            Text("Admin-Modus beenden", maxLines = 1, softWrap = false)
        }
        if (busy) Text("Sende …")
        androidx.compose.foundation.lazy.LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (App.adminDurchsagen.isNotEmpty()) {
                item { Text("Durchsagen (letzte 2 Tage)", style = MaterialTheme.typography.titleMedium) }
                items(App.adminDurchsagen.size) { di ->
                    val ds = App.adminDurchsagen[di]
                    val hm = java.time.format.DateTimeFormatter.ofPattern("dd.MM. HH:mm")
                    fun zeit(ms: Long) = java.time.Instant.ofEpochMilli(ms).atZone(java.time.ZoneId.systemDefault()).format(hm)
                    Card(Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text("${zeit(ds.zeit)} · ${ds.an}", style = MaterialTheme.typography.bodySmall)
                            Text(ds.text)
                            Text(
                                if (ds.zeit > System.currentTimeMillis()) "Geplant – wird erst dann angezeigt"
                                else if (ds.gelesen.isEmpty()) "Noch von niemandem gelesen"
                                else "Gelesen von: " + ds.gelesen.joinToString(", ") { (n, z) -> "$n (${zeit(z).substringAfter(' ')})" },
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                }
            }
            item { Text("Unterwegs", style = MaterialTheme.typography.titleMedium) }
            if (App.fahrerStatus.isEmpty()) item { Text("Keine Fahrer in den letzten 20 Std. gefunden.", style = MaterialTheme.typography.bodySmall) }
            items(App.fahrerStatus.size) { fi ->
                val f = App.fahrerStatus[fi]
                val fmt = java.time.format.DateTimeFormatter.ofPattern("HH:mm")
                fun hhmm(ms: Long) = java.time.Instant.ofEpochMilli(ms).atZone(java.time.ZoneId.systemDefault()).format(fmt)
                val minuten = (System.currentTimeMillis() - f.zeit) / 60000
                val gesamt = f.objekte.size
                val erledigt = f.objekte.distinct().sumOf { o -> minOf(f.besuche[o] ?: 0, f.objekte.count { it == o }) }
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text((if (f.ende) "✔ " else "🚗 ") + f.fahrer + (if (f.beifahrer.isNotBlank()) " / ${f.beifahrer}" else ""),
                            style = MaterialTheme.typography.titleSmall)
                        Text("${f.tour} • ${f.fahrzeug}", style = MaterialTheme.typography.bodySmall)
                        Text("Start ${hhmm(f.start)} • " + (if (f.ende) "beendet ${hhmm(f.zeit)}" else "zuletzt aktiv vor $minuten Min" + (if (minuten > 30) " (evtl. offline)" else "")),
                            style = MaterialTheme.typography.bodySmall)
                        Text("$erledigt von $gesamt Stopps angefahren" + (if (f.aktiv.isNotBlank()) " • gerade bei ${f.aktiv}" else ""),
                            color = MaterialTheme.colorScheme.tertiary)
                        val seen = mutableMapOf<String, Int>()
                        Text(buildAnnotatedString {
                            f.objekte.forEachIndexed { i, o ->
                                val k = (seen[o] ?: 0) + 1; seen[o] = k
                                if (i > 0) append("  ")
                                val stand = when {
                                    "$o#$k" in f.nicht -> StoppStand.NICHT
                                    f.aktiv == o && k == (f.besuche[o] ?: 0) -> StoppStand.HIER
                                    k <= (f.besuche[o] ?: 0) -> StoppStand.ERLEDIGT
                                    else -> StoppStand.OFFEN
                                }
                                withStyle(SpanStyle(color = stand.farbe, fontWeight = FontWeight.Bold)) { append(stand.zeichen) }
                                append(o)
                            }
                        }, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            item { Text("Touren verwalten" + (if (App.nurFreigegeben || App.tagesplanung) " (heute geplant)" else ""), style = MaterialTheme.typography.titleMedium) }
            item { Button(modifier = Modifier.fillMaxWidth(), onClick = { neueTour = true }) { Text("➕ Neue Tour anlegen", maxLines = 1, softWrap = false) } }
            val aktuelle = App.tourenJetzt()
            items(aktuelle.size) { ti ->
                val t = aktuelle[ti]
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(t.name, style = MaterialTheme.typography.titleMedium)
                        val z = App.fahrerVon(t)
                        if (z.isNotEmpty()) Text("Eingeteilt: ${z.joinToString(" / ")}", color = MaterialTheme.colorScheme.tertiary)
                        t.objekte.forEachIndexed { i, oid ->
                            Column(Modifier.fillMaxWidth()) {
                                Text("${i + 1}. $oid ${App.objekte[oid]?.name ?: ""}")
                                TextButton(onClick = { remove = t to oid }, modifier = Modifier.align(Alignment.End)) {
                                    Text("Entfernen / übergeben", maxLines = 1, softWrap = false)
                                }
                            }
                        }
                        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { add = t }) { Text("Objekt hinzufügen", maxLines = 1, softWrap = false) }
                        OutlinedButton(modifier = Modifier.fillMaxWidth(), onClick = { assign = t }) { Text("Tour zuweisen", maxLines = 1, softWrap = false) }
                    }
                }
            }
        }
    }
    if (durchsageDlg) {
        var text by remember { mutableStateOf("") }
        val alle = "alle Streifen"
        var an by remember { mutableStateOf(alle) }
        AlertDialog(
            onDismissRequest = { durchsageDlg = false },
            title = { Text("📢 Durchsage senden") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    OutlinedTextField(text, { text = it }, label = { Text("Text für die Fahrer") }, minLines = 3, modifier = Modifier.fillMaxWidth())
                    Picker("Empfänger", an, listOf(alle) + App.mitarbeiter) { an = it }
                    Text("Erscheint bei den Fahrern als Popup, bis sie „Gelesen“ drücken (nur bei laufender App).", style = MaterialTheme.typography.bodySmall)
                }
            },
            confirmButton = {
                TextButton(enabled = text.isNotBlank() && !busy, onClick = {
                    durchsageDlg = false
                    busy = true
                    scope.launch {
                        val e = App.sendeDurchsage(text, if (an == alle) "" else an)
                        busy = false
                        Toast.makeText(ctx, e ?: "Durchsage gesendet.", Toast.LENGTH_LONG).show()
                        if (e == null) App.ladeDurchsagenStand()
                    }
                }) { Text("Senden") }
            },
            dismissButton = { TextButton(onClick = { durchsageDlg = false }) { Text("Abbrechen") } },
        )
    }
    if (neueTour) {
        var name by remember { mutableStateOf("") }
        var ids by remember { mutableStateOf("") }
        val liste = ids.split(",", " ", "\n").map { it.trim() }.filter { it.isNotEmpty() }
        val unbekannt = liste.filter { it !in App.objekte }
        AlertDialog(
            onDismissRequest = { neueTour = false },
            title = { Text("Neue Tour anlegen") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    OutlinedTextField(name, { name = it }, label = { Text("Name der Tour") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(ids, { ids = it }, label = { Text("Objekt-IDs (mit Komma getrennt, in Fahrreihenfolge)") }, modifier = Modifier.fillMaxWidth())
                    if (liste.isNotEmpty()) Text(liste.joinToString("\n") { "$it ${App.objekte[it]?.name ?: "– nicht in der Objektliste"}" }, style = MaterialTheme.typography.bodySmall)
                    Text("Gilt nur für heute/Nacht (20 Std). Zuweisen an einen Fahrer danach über „Tour zuweisen“.", style = MaterialTheme.typography.bodySmall)
                }
            },
            confirmButton = {
                TextButton(enabled = name.isNotBlank() && liste.isNotEmpty() && unbekannt.isEmpty(), onClick = {
                    neueTour = false
                    run("tour_neu", Tour("admin-" + java.util.UUID.randomUUID().toString().take(8), name.trim(), "", emptyList()), oid = liste.joinToString(","), name = name.trim())
                }) { Text("Anlegen") }
            },
            dismissButton = { TextButton(onClick = { neueTour = false }) { Text("Abbrechen") } },
        )
    }
    remove?.let { (t, oid) ->
        val andere = App.tourenJetzt().filter { it.id != t.id }
        AlertDialog(
            onDismissRequest = { remove = null },
            title = { Text("Objekt $oid ${App.objekte[oid]?.name ?: ""}") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text("aus „${t.name}“ nehmen und …")
                    andere.forEach { o ->
                        TextButton(onClick = { remove = null; run("verschieben", t, oid, nach = o.id) }) { Text("→ an „${o.name}“ übergeben") }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { remove = null; run("entfernen", t, oid) }) { Text("Nur entfernen") } },
            dismissButton = { TextButton(onClick = { remove = null }) { Text("Abbrechen") } },
        )
    }
    add?.let { t ->
        var id by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { add = null },
            title = { Text("Objekt zu „${t.name}“ hinzufügen") },
            text = {
                Column {
                    OutlinedTextField(id, { id = it.trim() }, label = { Text("Objekt-ID") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    if (id.isNotBlank()) Text(App.objekte[id]?.name ?: "ID nicht in der Objektliste", style = MaterialTheme.typography.bodySmall)
                }
            },
            confirmButton = { TextButton(enabled = id.isNotBlank(), onClick = { add = null; run("hinzufuegen", t, id) }) { Text("Hinzufügen") } },
            dismissButton = { TextButton(onClick = { add = null }) { Text("Abbrechen") } },
        )
    }
    assign?.let { t ->
        AlertDialog(
            onDismissRequest = { assign = null },
            title = { Text("„${t.name}“ zuweisen an") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    App.mitarbeiter.forEach { m ->
                        TextButton(onClick = { assign = null; run("zuweisen", t, fahrer = m) }) { Text(m) }
                    }
                }
            },
            confirmButton = { TextButton(onClick = { assign = null; run("zuweisen", t, fahrer = "") }) { Text("Zuweisung löschen") } },
            dismissButton = { TextButton(onClick = { assign = null }) { Text("Abbrechen") } },
        )
    }
}


/** Administrator: Vorkommnis-Arten (wichtig / Foto) und Textbausteine ändern – gilt für alle Handys und die Leitstelle. */
@Composable
fun VorgabenScreen(onBack: () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var arten by remember {
        mutableStateOf(App.kategorien.map { (n, w) -> Triple(n, w, App.fotoErlaubt(n)) })
    }
    var bausteine by remember { mutableStateOf(App.textVorschlaege) }
    var neueArt by remember { mutableStateOf("") }
    var neuerBaustein by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var umbenennen by remember { mutableStateOf<Int?>(null) }
    Column(
        Modifier.fillMaxSize().padding(16.dp).verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Text("📋 Vorgaben", style = MaterialTheme.typography.headlineSmall)
        Button(onClick = onBack, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("← Zurück (ohne Speichern)") }
        Text("Vorkommnis-Arten", style = MaterialTheme.typography.titleMedium)
        Text("❗ wichtig = Leitstelle prüft vor dem Kunden-Wachbuch · 📷 = Fotos erlaubt. Reihenfolge mit ↑ ↓.",
            style = MaterialTheme.typography.bodySmall)
        arten.forEachIndexed { i, (n, w, f) ->
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(horizontal = 8.dp, vertical = 4.dp)) {
                    Text(n, fontWeight = FontWeight.Bold, modifier = Modifier.clickable { umbenennen = i }.padding(4.dp))
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.horizontalScroll(rememberScrollState())) {
                        Checkbox(checked = w, onCheckedChange = { c -> arten = arten.mapIndexed { k, x -> if (k == i) x.copy(second = c) else x } })
                        Text("❗ wichtig")
                        Checkbox(checked = f, onCheckedChange = { c -> arten = arten.mapIndexed { k, x -> if (k == i) x.copy(third = c) else x } })
                        Text("📷 Foto")
                        TextButton(enabled = i > 0, onClick = { arten = arten.toMutableList().also { it.add(i - 1, it.removeAt(i)) } }) { Text("↑") }
                        TextButton(enabled = i < arten.size - 1, onClick = { arten = arten.toMutableList().also { it.add(i + 1, it.removeAt(i)) } }) { Text("↓") }
                        TextButton(onClick = { umbenennen = i }) { Text("Name") }
                        TextButton(onClick = { arten = arten.filterIndexed { k, _ -> k != i } }) { Text("Löschen") }
                    }
                }
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(neueArt, { neueArt = it }, label = { Text("Neue Art, z. B. Licht aus") }, singleLine = true,
                modifier = Modifier.weight(1f))
            TextButton(enabled = neueArt.isNotBlank() && arten.none { it.first.equals(neueArt.trim(), true) }, onClick = {
                arten = arten + Triple(neueArt.trim(), false, false); neueArt = ""
            }) { Text("+ Dazu") }
        }
        Text("Textbausteine (Vorschläge beim Tippen)", style = MaterialTheme.typography.titleMedium)
        bausteine.forEachIndexed { i, b ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(b, Modifier.weight(1f))
                TextButton(onClick = { bausteine = bausteine.filterIndexed { k, _ -> k != i } }) { Text("Löschen") }
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(neuerBaustein, { neuerBaustein = it }, label = { Text("Neuer Textbaustein") },
                modifier = Modifier.weight(1f))
            TextButton(enabled = neuerBaustein.isNotBlank(), onClick = { bausteine = bausteine + neuerBaustein.trim(); neuerBaustein = "" }) {
                Text("+ Dazu")
            }
        }
        Button(enabled = !busy, modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp), onClick = {
            busy = true
            scope.launch {
                val e = App.vorgabenSpeichern(arten, bausteine)
                busy = false
                Toast.makeText(ctx, e ?: "Gespeichert – gilt für alle Handys (beim nächsten Abgleich) und die Leitstelle", Toast.LENGTH_LONG).show()
                if (e == null) onBack()
            }
        }) { Text(if (busy) "Speichere …" else "Speichern") }
        Text("Bereits geschriebene Wachbuch-Einträge bleiben unverändert.", style = MaterialTheme.typography.bodySmall)
    }
    umbenennen?.let { i ->
        var name by remember(i) { mutableStateOf(arten.getOrNull(i)?.first ?: "") }
        AlertDialog(
            onDismissRequest = { umbenennen = null },
            title = { Text("Art umbenennen") },
            text = { OutlinedTextField(name, { name = it }, singleLine = true, modifier = Modifier.fillMaxWidth()) },
            confirmButton = {
                TextButton(enabled = name.isNotBlank(), onClick = {
                    arten = arten.mapIndexed { k, x -> if (k == i) x.copy(first = name.trim()) else x }; umbenennen = null
                }) { Text("OK") }
            },
            dismissButton = { TextButton(onClick = { umbenennen = null }) { Text("Abbrechen") } },
        )
    }
}

/** Besonderheit am Objekt eintragen (z. B. Fremdfirma vor Ort) – mit „gilt bis“. Die Leitstelle prüft sie. */
@Composable
fun BesonderheitDialog(oid: String, onDismiss: () -> Unit) {
    val fmt = DateTimeFormatter.ofPattern("dd.MM.yyyy")
    var text by remember { mutableStateOf("") }
    var bis by remember { mutableStateOf(LocalDate.now().format(fmt)) }
    val datum = runCatching { LocalDate.parse(bis.trim(), fmt) }.getOrNull()
    val ok = text.isNotBlank() && datum != null && !datum.isBefore(LocalDate.now())
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Besonderheit – $oid ${App.objekte[oid]?.name ?: ""}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(value = text, onValueChange = { text = it }, label = { Text("Was ist zu beachten?") },
                    placeholder = { Text("z. B. Fa. Müller vor Ort, Tor offen") }, modifier = Modifier.fillMaxWidth(), minLines = 2)
                Text("Gilt bis:", fontWeight = FontWeight.Bold)
                Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf("Heute" to 0L, "Morgen" to 1L, "3 Tage" to 3L, "1 Woche" to 7L, "1 Monat" to 30L).forEach { (t, n) ->
                        OutlinedButton(onClick = { bis = LocalDate.now().plusDays(n).format(fmt) }) { Text(t) }
                    }
                }
                OutlinedTextField(value = bis, onValueChange = { bis = it }, label = { Text("Gilt bis einschließlich (TT.MM.JJJJ)") },
                    singleLine = true, isError = datum == null || datum.isBefore(LocalDate.now()), modifier = Modifier.fillMaxWidth())
                Text("Die Leitstelle bekommt die Besonderheit zur Prüfung, die anderen Streifen sehen sie sofort.",
                    style = MaterialTheme.typography.bodySmall)
            }
        },
        confirmButton = {
            Button(enabled = ok, onClick = { datum?.let { App.bsEintragen(oid, text, it) }; onDismiss() }) { Text("Eintragen") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}

/** Anwesenheit der Wachkraft ins Wachbuch: von–bis aus den Objektzeiten, Verlängerung nur mit Grund. */
@Composable
fun WachkraftDialog(oid: String, onDismiss: () -> Unit, gespeichert: () -> Unit) {
    val o = App.objekte[oid]
    val vorgabe = remember(oid) {
        val plan = o?.let { App.planHeute(it) }?.firstOrNull { it.art == "W" && it.zeit.isNotEmpty() }
        val text = App.zeitenHeute(oid) ?: plan?.let { "${it.zeit}-${it.bis}" } ?: App.zeitenStandard(o)
        val zeiten = Regex("\\d{1,2}:\\d{2}").findAll(text).map { it.value }.toList()
        (zeiten.getOrNull(0) ?: "") to (zeiten.getOrNull(1) ?: "")
    }
    var von by rememberSaveable { mutableStateOf(vorgabe.first) }
    var bis by rememberSaveable { mutableStateOf(vorgabe.second) }
    var laenger by rememberSaveable { mutableStateOf("") }
    var grund by rememberSaveable { mutableStateOf("") }
    fun uhrzeit(s: String) = Regex("([01]?\\d|2[0-3]):[0-5]\\d").matches(s.trim())
    val gueltig = uhrzeit(von) && uhrzeit(bis) && (laenger.isBlank() || (uhrzeit(laenger) && grund.trim().length >= 5))
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Wachkraft vor Ort – $oid") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(von, { von = it }, label = { Text("von / Aufschluss (HH:MM)") }, singleLine = true)
                OutlinedTextField(bis, { bis = it }, label = { Text("bis / Verschluss (HH:MM)") }, singleLine = true)
                OutlinedTextField(laenger, { laenger = it }, label = { Text("Länger geblieben bis (sonst leer)") }, singleLine = true)
                if (laenger.isNotBlank()) OutlinedTextField(grund, { grund = it }, label = { Text("Grund der Verlängerung") })
            }
        },
        confirmButton = {
            Button(enabled = gueltig, onClick = {
                val zusatz = if (laenger.isBlank()) "" else ", verlängert bis ${laenger.trim()} Uhr: ${grund.trim()}"
                App.addEvent("kontrolle", objekt = oid, text = "Wachkraft vor Ort von ${von.trim()} bis ${bis.trim()} Uhr$zusatz",
                    extra = mapOf("von" to von.trim(), "bis" to bis.trim(), "laengerBis" to laenger.trim(), "wachkraftVorOrt" to "true"))
                App.markVisited(oid)
                gespeichert()
                onDismiss()
            }) { Text("Ins Wachbuch") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}

/** Objektzeiten nur für heute ändern (Wachkraft vor Ort). Geht als Besonderheit „bis heute“ an die Leitstelle,
 *  die anderen Streifen sehen die geänderten Zeiten beim Objekt. */
@Composable
fun ZeitenDialog(oid: String, onDismiss: () -> Unit) {
    val o = App.objekte[oid]
    var zeiten by remember { mutableStateOf(App.zeitenHeute(oid) ?: App.zeitenStandard(o)) }
    var grund by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Objektzeiten heute – $oid ${o?.name ?: ""}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Feste Zeiten: " + App.zeitenStandard(o).ifBlank { "keine" }, style = MaterialTheme.typography.bodySmall)
                Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf("18:00–22:00", "06:00–08:00", "08:00–14:00").forEach { z ->
                        OutlinedButton(onClick = { zeiten = (zeiten.split(",").map { it.trim() }.filter { it.isNotEmpty() } + z)
                            .distinct().joinToString(", ") }) { Text("+ $z") }
                    }
                }
                OutlinedTextField(value = zeiten, onValueChange = { zeiten = it }, label = { Text("Zeiten heute (von–bis, mit Komma)") },
                    modifier = Modifier.fillMaxWidth())
                OutlinedTextField(value = grund, onValueChange = { grund = it }, label = { Text("Grund (freiwillig)") },
                    modifier = Modifier.fillMaxWidth())
                Text("Gilt nur heute. Die Leitstelle bekommt einen Hinweis.", style = MaterialTheme.typography.bodySmall)
            }
        },
        confirmButton = {
            Button(enabled = zeiten.isNotBlank(), onClick = {
                App.bsEintragen(oid, "Objektzeiten heute: ${zeiten.trim()} Uhr" + (if (grund.isNotBlank()) " – ${grund.trim()}" else ""),
                    LocalDate.now(), zeiten)
                onDismiss()
            }) { Text("Speichern") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Abbrechen") } },
    )
}

/** Stand eines Stopps in der Tourliste: Symbol und Farbe (grün erledigt, rot nicht durchgeführt, gelb gerade dort, grau offen). */
enum class StoppStand(val zeichen: String, val farbe: Color) {
    ERLEDIGT("✓", Color(0xFF2E9E4F)),
    NICHT("✕", Color(0xFFD32F2F)),
    HIER("●", Color(0xFFF2A900)),
    OFFEN("○", Color(0xFF8A94A6)),
}

/** Runder farbiger Stand-Knopf links in der Tourliste. */
@Composable
fun StoppSymbol(stand: StoppStand) {
    val voll = stand != StoppStand.OFFEN
    Box(
        Modifier.size(34.dp)
            .then(if (voll) Modifier.background(stand.farbe, CircleShape) else Modifier.border(2.dp, stand.farbe, CircleShape)),
        contentAlignment = Alignment.Center,
    ) {
        if (stand != StoppStand.OFFEN) Text(stand.zeichen, color = Color.White, fontWeight = FontWeight.Bold,
            style = MaterialTheme.typography.titleMedium)
    }
}

/** Kräftige Knopffarben für die wichtigsten Schritte am Objekt (gut erkennbar auch bei Sonne). */
val KNOPF_GRUEN = Color(0xFF2E9E4F)
val KNOPF_BLAU = Color(0xFF1E6FD9)

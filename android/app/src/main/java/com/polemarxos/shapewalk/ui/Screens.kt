package com.polemarxos.shapewalk.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.media.MediaMetadataRetriever
import androidx.compose.animation.core.Animatable
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.*
import androidx.compose.material.icons.filled.*
import androidx.compose.material.icons.outlined.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.polemarxos.shapewalk.*
import com.polemarxos.shapewalk.R
import com.polemarxos.shapewalk.core.*
import com.polemarxos.shapewalk.core.State
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.math.cos
import kotlin.math.sin

fun subjectIcon(s: Subject): ImageVector = when (s) {
    Subject.Object -> Icons.Outlined.ViewInAr
    Subject.Large -> Icons.Outlined.DirectionsCar
    Subject.Person -> Icons.Outlined.Person
    Subject.Room -> Icons.Outlined.MeetingRoom
}

fun howMany(photos: Int, videos: Int): String {
    val p = if (photos == 1) L("1 photo", "1 φωτογραφία") else L("$photos photos", "$photos φωτογραφίες")
    val v = L("$videos video", "$videos βίντεο")
    return if (videos == 0) p else if (photos == 0) v else "$p, $v"
}

/** A small picture of a photo or video, read in the background. */
@Composable
fun Thumb(f: File?, modifier: Modifier = Modifier) {
    val pic by produceState<ImageBitmap?>(null, f) {
        value = if (f == null) null else withContext(Dispatchers.IO) { try { thumbnail(f)?.asImageBitmap() } catch (_: Exception) { null } }
    }
    Box(modifier.clip(RoundedCornerShape(12.dp)).background(C.Surface2), Alignment.Center) {
        pic?.let { Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) } ?: Icon(Icons.Outlined.Image, null, tint = C.Muted)
        if (f != null && f.extension.lowercase() in Scan.VIDEO) Icon(Icons.Filled.PlayCircle, null, Modifier.size(32.dp), tint = Color.White)
    }
}

private fun thumbnail(f: File): Bitmap? {
    if (f.extension.lowercase() in Scan.VIDEO) return MediaMetadataRetriever().use { it.setDataSource(f.path); it.getScaledFrameAtTime(0, MediaMetadataRetriever.OPTION_CLOSEST_SYNC, 320, 320) }
    val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeFile(f.path, o)
    var n = 1
    while (minOf(o.outWidth, o.outHeight) / (n * 2) >= 240) n *= 2
    val b = BitmapFactory.decodeFile(f.path, BitmapFactory.Options().apply { inSampleSize = n }) ?: return null
    val turn = when (try { android.media.ExifInterface(f.path).getAttributeInt(android.media.ExifInterface.TAG_ORIENTATION, 1) } catch (_: java.io.IOException) { 1 }) { 3 -> 180f; 6 -> 90f; 8 -> 270f; else -> 0f }
    return if (turn == 0f) b else Bitmap.createBitmap(b, 0, 0, b.width, b.height, android.graphics.Matrix().apply { postRotate(turn) }, true)
}

@Composable
private fun RoundIcon(icon: ImageVector, text: String, onClick: () -> Unit, modifier: Modifier = Modifier, tint: Color = C.Text) = IconButton(onClick, modifier) { Icon(icon, text, tint = tint) }

// ---- the list ----

@Composable
fun HomeScreen(scans: List<Scan>, devices: List<Device>, onNew: () -> Unit, onOpen: (Scan) -> Unit, onComputer: () -> Unit, onSettings: () -> Unit, newer: String = "", onUpdate: () -> Unit = {}) = Column(Modifier.fillMaxSize().background(C.Bg).systemBarsPadding()) {
    Row(Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Image(painterResource(R.drawable.ic_logo), null, Modifier.size(38.dp))
        Spacer(Modifier.width(10.dp))
        Text("ShapeWalk", Modifier.weight(1f), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
        RoundIcon(Icons.Outlined.Settings, L("Settings", "Ρυθμίσεις"), onSettings)
    }
    LazyColumn(Modifier.weight(1f), contentPadding = PaddingValues(horizontal = 16.dp, vertical = 4.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        if (newer != "") item { Quiet(L("Version $newer is out", "Βγήκε η έκδοση $newer"), onUpdate, Modifier.fillMaxWidth(), Icons.Outlined.Download) }
        item { ComputerCard(devices, onComputer) }
        if (scans.isEmpty()) item {
            Column(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 36.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Image(painterResource(R.drawable.ic_logo), null, Modifier.size(120.dp))
                Spacer(Modifier.height(20.dp))
                Text(L("Walk around an object and get a 3D model", "Περπάτα γύρω από ένα αντικείμενο και πάρε ένα 3D μοντέλο"), style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
                Spacer(Modifier.height(8.dp))
                Text(L("The phone takes the photos, the computer builds the model.", "Το κινητό βγάζει τις φωτογραφίες, ο υπολογιστής φτιάχνει το μοντέλο."), color = C.Muted, textAlign = TextAlign.Center)
            }
        }
        items(scans, key = { it.dir.name }) { s ->
            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(C.Surface).clickable { onOpen(s) }.padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
                Thumb(s.files.firstOrNull(), Modifier.size(64.dp))
                Column(Modifier.weight(1f).padding(horizontal = 14.dp)) {
                    Text(s.name, maxLines = 1, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.SemiBold)
                    Text(howMany(s.photos.size, s.videos.size), color = C.Muted, style = MaterialTheme.typography.bodyMedium)
                }
                if (s.sent > 0) Icon(Icons.Filled.CheckCircle, L("Sent", "Στάλθηκε"), tint = C.Green)
            }
        }
    }
    Big(L("New scan", "Νέα σάρωση"), onNew, Modifier.fillMaxWidth().padding(16.dp), icon = Icons.Filled.Add)
}

@Composable
private fun ComputerCard(devices: List<Device>, onClick: () -> Unit) = Row(
    Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(C.Surface).clickable(onClick = onClick).padding(horizontal = 16.dp, vertical = 14.dp), verticalAlignment = Alignment.CenterVertically) {
    val d = devices.firstOrNull { it.online } ?: devices.firstOrNull()
    Icon(Icons.Outlined.Computer, null, tint = if (d?.online == true) C.Green else C.BlueSoft)
    Column(Modifier.weight(1f).padding(horizontal = 14.dp)) {
        Text(d?.peer?.name ?: L("Connect with a computer", "Σύνδεση με υπολογιστή"), maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(when { d == null -> L("Scan the QR code of ShapeWalk for Windows", "Σκάναρε το QR του ShapeWalk για Windows"); d.online -> L("Ready to receive", "Έτοιμος να λάβει"); else -> L("Open ShapeWalk there before you send", "Άνοιξε εκεί το ShapeWalk πριν στείλεις") },
            color = C.Muted, style = MaterialTheme.typography.bodySmall)
    }
    Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, null, tint = C.Muted)
}

// ---- a new scan ----

data class Plan(val name: String, val subject: Subject, val turntable: Boolean)

@Composable
fun NewScreen(onBack: () -> Unit, onPhotos: (Plan) -> Unit, onVideo: (Plan) -> Unit, onGallery: (Plan) -> Unit) = Column(Modifier.fillMaxSize().background(C.Bg)) {
    var name by remember { mutableStateOf("") }
    var subject by remember { mutableStateOf(Subject.Object) }
    var plate by remember { mutableStateOf(false) }
    fun plan() = Plan(name, subject, plate && subject == Subject.Object)
    TopBar(L("New scan", "Νέα σάρωση"), onBack)
    Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(L("What will you photograph?", "Τι θα φωτογραφίσεις;"), fontWeight = FontWeight.SemiBold)
        for (pair in Subject.entries.chunked(2)) Row(Modifier.height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            for (s in pair) {
                val on = s == subject
                Column(Modifier.weight(1f).fillMaxHeight().heightIn(min = 84.dp).clip(RoundedCornerShape(16.dp)).background(if (on) C.Blue.copy(alpha = 0.22f) else C.Surface)
                    .border(if (on) 2.dp else 1.dp, if (on) C.Blue else C.Border, RoundedCornerShape(16.dp)).clickable(role = Role.RadioButton) { subject = s }.padding(12.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
                    Icon(subjectIcon(s), null, tint = if (on) C.BlueSoft else C.Muted)
                    Spacer(Modifier.height(6.dp))
                    Text(subjectName(s), textAlign = TextAlign.Center, style = MaterialTheme.typography.bodyMedium)
                }
            }
        }
        Text(tip(subject, plate), color = C.Muted, style = MaterialTheme.typography.bodyMedium)
        if (subject == Subject.Object) Toggle(L("The object turns, not me", "Γυρίζει το αντικείμενο, όχι εγώ"), L("On a rotating plate, with the phone on a stand", "Σε περιστρεφόμενη βάση, με το κινητό σε στήριγμα"), plate) { plate = it }
        OutlinedTextField(name, { name = it.take(60) }, Modifier.fillMaxWidth(), label = { Text(L("Name (optional)", "Όνομα (προαιρετικά)")) }, singleLine = true, shape = RoundedCornerShape(14.dp), colors = fieldColors())
        Big(L("Take photos", "Λήψη φωτογραφιών"), { onPhotos(plan()) }, Modifier.fillMaxWidth(), icon = Icons.Filled.PhotoCamera)
        Quiet(L("Record a video", "Εγγραφή βίντεο"), { onVideo(plan()) }, Modifier.fillMaxWidth(), Icons.Filled.Videocam)
        Quiet(L("From the gallery", "Από τη συλλογή"), { onGallery(plan()) }, Modifier.fillMaxWidth(), Icons.Outlined.PhotoLibrary)
        Text(L("Photos give the best model. Video is quicker, with less detail.", "Οι φωτογραφίες δίνουν το καλύτερο μοντέλο. Το βίντεο είναι πιο γρήγορο, με λιγότερη λεπτομέρεια."), color = C.Muted, style = MaterialTheme.typography.bodySmall)
        Spacer(Modifier.navigationBarsPadding().height(16.dp))
    }
}

private fun tip(s: Subject, plate: Boolean) = when {
    s == Subject.Object && plate -> L("Use a plain, empty background. Shiny and transparent things don't work well.", "Βάλε από πίσω άδειο, μονόχρωμο φόντο. Γυαλιστερά και διάφανα πράγματα δεν βγαίνουν καλά.")
    s == Subject.Object -> L("Put it on something with a pattern, like a newspaper, with space to walk around it. Shiny and transparent things don't work well.", "Βάλ' το πάνω σε κάτι με σχέδια, π.χ. εφημερίδα, με χώρο να περπατήσεις γύρω του. Γυαλιστερά και διάφανα πράγματα δεν βγαίνουν καλά.")
    s == Subject.Large -> L("Best on a cloudy day, or when it is all in the shade. Leave room to walk all the way around.", "Καλύτερα με συννεφιά ή όταν είναι όλο στη σκιά. Να μπορείς να περπατήσεις ολόγυρα.")
    s == Subject.Person -> L("The person must stay completely still for one or two minutes. Even light, no strong shadows.", "Ο άνθρωπος πρέπει να μείνει τελείως ακίνητος για ένα-δύο λεπτά. Ομοιόμορφο φως, χωρίς έντονες σκιές.")
    else -> L("Turn on all the lights. Plain white walls and mirrors don't come out well.", "Άναψε όλα τα φώτα. Άδειοι λευκοί τοίχοι και καθρέφτες δεν βγαίνουν καλά.")
}

// ---- the camera ----

/** What the camera screen shows, apart from the picture itself. */
data class CameraState(val video: Boolean, val running: Boolean, val auto: Boolean, val ready: Boolean, val count: Int, val seconds: Int, val hint: String, val broken: String, val guide: Guide?, val here: Shot?, val version: Int, val taken: Int, val last: File?, val locked: Boolean)

@Composable
fun CameraScreen(s: CameraState, onPress: () -> Unit, onAuto: (Boolean) -> Unit, onRelock: () -> Unit, onDone: () -> Unit, picture: @Composable () -> Unit) = Box(Modifier.fillMaxSize().background(Color.Black)) {
    picture()
    val flash = remember { Animatable(0f) }
    LaunchedEffect(s.taken) { if (s.taken > 0) { flash.snapTo(1f); flash.animateTo(0f) } }
    if (flash.value > 0f) Box(Modifier.fillMaxSize().border(6.dp, C.Green.copy(alpha = flash.value)))

    Column(Modifier.align(Alignment.TopCenter).fillMaxWidth().statusBarsPadding().padding(12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        val t = s.broken.ifEmpty { s.hint }
        if (t != "") Text(t, Modifier.clip(RoundedCornerShape(16.dp)).background(Color.Black.copy(alpha = 0.66f)).padding(horizontal = 18.dp, vertical = 12.dp), color = Color.White,
            style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
    }

    Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Color.Black.copy(alpha = 0.5f)).navigationBarsPadding().padding(horizontal = 16.dp, vertical = 12.dp)) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            if (s.guide != null && s.guide.rings.isNotEmpty()) RingMap(s.guide, s.here, s.version, Modifier.size(132.dp)) else Spacer(Modifier.height(48.dp))
            Column(Modifier.weight(1f).padding(start = 12.dp), horizontalAlignment = Alignment.End) {
                if (!s.video) Row(Modifier.clip(RoundedCornerShape(50)).background(C.Surface2)) {
                    for ((on, name) in listOf(true to L("Auto", "Αυτόματα"), false to L("One by one", "Ένα-ένα")))
                        Text(name, Modifier.clip(RoundedCornerShape(50)).background(if (s.auto == on) C.Blue else Color.Transparent).clickable(role = Role.RadioButton) { onAuto(on) }.padding(horizontal = 14.dp, vertical = 9.dp), color = Color.White, style = MaterialTheme.typography.bodyMedium, maxLines = 1)
                }
                if (s.locked && !(s.video && s.running)) TextButton(onRelock) { Icon(Icons.Filled.CenterFocusStrong, null, Modifier.size(18.dp), tint = Color.White); Spacer(Modifier.width(6.dp)); Text(L("Focus and light again", "Ξανά εστίαση και φως"), color = Color.White, style = MaterialTheme.typography.bodySmall) }
            }
        }
        Spacer(Modifier.height(10.dp))
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
                if (s.video) Text(if (s.running) "%d:%02d".format(s.seconds / 60, s.seconds % 60) else "", color = Color.White, style = MaterialTheme.typography.titleLarge)
                else { if (s.last != null) Thumb(s.last, Modifier.size(52.dp)); Spacer(Modifier.width(10.dp)); Text("${s.count}", color = Color.White, style = MaterialTheme.typography.titleLarge) }
            }
            Shutter(s, onPress)
            Box(Modifier.weight(1f), Alignment.CenterEnd) {
                FilledIconButton(onDone, Modifier.size(56.dp), colors = IconButtonDefaults.filledIconButtonColors(containerColor = if (s.guide?.allDone == true) C.Green else C.Surface2, contentColor = Color.White)) {
                    if (s.count == 0 && !s.running) Icon(Icons.Filled.Close, L("Close", "Κλείσιμο")) else Icon(Icons.Filled.Check, L("Done", "Τέλος"))
                }
            }
        }
    }
}

@Composable
private fun Shutter(s: CameraState, onPress: () -> Unit) {
    val text = when { s.running -> L("Stop", "Στοπ"); s.video || s.auto -> L("Start", "Έναρξη"); else -> L("Take a photo", "Λήψη") }
    Box(Modifier.size(80.dp).clip(CircleShape).border(4.dp, Color.White, CircleShape).clickable(s.ready, role = Role.Button, onClick = onPress).semantics { contentDescription = text }.padding(9.dp), Alignment.Center) {
        val c = if (s.video) C.Red else if (s.auto) C.Orange else Color.White
        when {
            s.running && s.video -> Box(Modifier.size(28.dp).clip(RoundedCornerShape(6.dp)).background(c))
            s.running -> Icon(Icons.Filled.Pause, null, Modifier.fillMaxSize(), tint = c)
            else -> Box(Modifier.fillMaxSize().clip(CircleShape).background(if (s.ready) c else C.Muted), Alignment.Center) { if (!s.video && s.auto) Icon(Icons.Filled.PlayArrow, null, Modifier.size(38.dp), tint = Color.White) }
        }
    }
}

/** The object from above: every photo fills a part of a ring. The outer ring is the low round. */
@Composable
fun RingMap(g: Guide, here: Shot?, version: Int, modifier: Modifier = Modifier) = Canvas(modifier.semantics { contentDescription = L("Map of the sides", "Χάρτης των πλευρών") }) {
    version.let { }          // drawn again with every photo
    val r = size.minDimension / 2
    val band = r * (if (g.rings.size > 2) 0.21f else 0.26f)
    val now = here?.let { g.ringOf(it.down) } ?: -1
    for ((i, ring) in g.rings.withIndex()) {
        val out = r - 6.dp.toPx() - i * (band + 3.dp.toPx()) - band / 2
        val w = 360f / ring.parts
        for (p in 0 until ring.parts) {
            // walking to the right (heading gets smaller) moves to the right from the bottom of the map
            val a = 90f + (p + 0.5f) * w
            val col = if (g.has(i, p)) C.Green else if (i == now) Color.White.copy(alpha = 0.55f) else Color.White.copy(alpha = if (ring.needed) 0.25f else 0.12f)
            drawArc(col, a - w / 2 + w * 0.08f, w * 0.84f, false, Offset(center.x - out, center.y - out), Size(out * 2, out * 2), style = Stroke(band * 0.86f))
        }
    }
    if (here != null && now >= 0) {
        val a = Math.toRadians((90f + wrap(here.heading - (g.start ?: here.heading))).toDouble())
        val at = r - 6.dp.toPx() - now * (band + 3.dp.toPx()) - band / 2
        val p = Offset(center.x + at * cos(a).toFloat(), center.y + at * sin(a).toFloat())
        drawCircle(Color.Black, 9.dp.toPx(), p); drawCircle(C.Orange, 7.dp.toPx(), p)
    }
    drawCircle(C.BlueSoft, 5.dp.toPx(), center)
}

// ---- one scan ----

@Composable
fun ScanScreen(s: Scan, sending: Sending?, network: Boolean, busyNote: String, onBack: () -> Unit, onMore: () -> Unit, onVideo: () -> Unit, onGallery: () -> Unit, onDelete: (File) -> Unit, onDeleteAll: () -> Unit, onRename: (String) -> Unit, onSend: () -> Unit, onCancel: () -> Unit) = Column(Modifier.fillMaxSize().background(C.Bg)) {
    var ask by remember { mutableStateOf("") }
    var pick by remember { mutableStateOf<File?>(null) }
    TopBar(s.name, onBack) {
        RoundIcon(Icons.Outlined.Edit, L("Rename", "Μετονομασία"), { ask = "name" })
        RoundIcon(Icons.Outlined.Delete, L("Delete scan", "Διαγραφή σάρωσης"), { ask = "delete" })
    }
    LazyVerticalGrid(GridCells.Adaptive(104.dp), Modifier.weight(1f), contentPadding = PaddingValues(16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        item(span = { GridItemSpan(maxLineSpan) }) {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(subjectName(s.subject) + "  ·  " + howMany(s.photos.size, s.videos.size) + "  ·  " + Names.size(s.bytes), color = C.Muted)
                if (busyNote != "") Note(busyNote, C.BlueSoft)
                if (s.videos.isEmpty() && s.photos.size in 1..19) Note(L("Few photos: some sides will probably be missing. 40 or more is good.", "Λίγες φωτογραφίες: μάλλον θα λείπουν πλευρές. Καλά είναι από 40 και πάνω."))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Quiet(L("Photos", "Φωτογραφίες"), onMore, Modifier.weight(1.35f), Icons.Filled.PhotoCamera)
                    Quiet(L("Video", "Βίντεο"), onVideo, Modifier.weight(1f), Icons.Filled.Videocam)
                }
                Quiet(L("From the gallery", "Από τη συλλογή"), onGallery, Modifier.fillMaxWidth(), Icons.Outlined.PhotoLibrary)
            }
        }
        items(s.files, key = { it.name }) { f -> Thumb(f, Modifier.aspectRatio(1f).clickable(onClickLabel = L("Delete", "Διαγραφή")) { pick = f }) }
    }
    Column(Modifier.fillMaxWidth().background(C.Surface).navigationBarsPadding().padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        val mine = sending?.takeIf { it.folder == s.dir.path }
        if (mine != null) {
            Text(status(mine), color = when (mine.state) { State.Failed -> C.Amber; State.Done -> C.Green; else -> C.Text })
            if (!mine.isOver) LinearProgressIndicator({ if (mine.total > 0) mine.done.toFloat() / mine.total else 0f }, Modifier.fillMaxWidth().height(6.dp), color = C.Blue, trackColor = C.Surface2, drawStopIndicator = {})
        } else if (!network) Text(L("This phone is not on a Wi-Fi network.", "Το κινητό δεν είναι σε δίκτυο Wi-Fi."), color = C.Amber)
        if (mine != null && !mine.isOver) Quiet(L("Cancel", "Ακύρωση"), onCancel, Modifier.fillMaxWidth(), Icons.Filled.Close)
        else Big(if (s.sent > 0) L("Send again", "Αποστολή ξανά") else L("Send to the computer", "Αποστολή στον υπολογιστή"), onSend, Modifier.fillMaxWidth(), s.files.isNotEmpty() && busyNote == "" && (sending == null || sending.isOver), Icons.AutoMirrored.Filled.Send)
    }
    when (ask) {
        "delete" -> Confirm(L("Delete \"${s.name}\"?", "Διαγραφή «${s.name}»;"), L("Its photos are deleted from this phone. They can't be brought back.", "Οι φωτογραφίες του διαγράφονται από το κινητό και δεν επιστρέφουν."), { ask = "" }) { ask = ""; onDeleteAll() }
        "name" -> {
            var name by remember { mutableStateOf(s.name) }
            AlertDialog({ ask = "" }, { TextButton({ ask = ""; if (name.isNotBlank()) onRename(name.trim()) }) { Text(L("Save", "Αποθήκευση")) } }, dismissButton = { TextButton({ ask = "" }) { Text(L("Cancel", "Άκυρο")) } },
                title = { Text(L("Name", "Όνομα")) }, text = { OutlinedTextField(name, { name = it.take(60) }, singleLine = true, colors = fieldColors()) })
        }
    }
    pick?.let { f -> PhotoDialog(f, { pick = null }) { pick = null; onDelete(f) } }
}

@Composable
private fun PhotoDialog(f: File, onClose: () -> Unit, onDelete: () -> Unit) = AlertDialog(onClose, { TextButton(onClose) { Text(L("Close", "Κλείσιμο")) } },
    dismissButton = { TextButton(onDelete) { Text(L("Delete", "Διαγραφή"), color = C.Red) } }, title = { Text(f.name) }, text = { Thumb(f, Modifier.fillMaxWidth().aspectRatio(0.8f)) })

@Composable
fun Confirm(title: String, text: String, onNo: () -> Unit, onYes: () -> Unit) = AlertDialog(onNo, { TextButton(onYes) { Text(L("Delete", "Διαγραφή"), color = C.Red) } },
    dismissButton = { TextButton(onNo) { Text(L("Cancel", "Άκυρο")) } }, title = { Text(title) }, text = { Text(text) })

// ---- the computer ----

@Composable
fun ComputerScreen(devices: List<Device>, busy: Boolean, status: String, failed: Boolean, network: Boolean, onBack: () -> Unit, onScan: () -> Unit, onForget: (Peer) -> Unit) = Column(Modifier.fillMaxSize().background(C.Bg)) {
    TopBar(L("Computer", "Υπολογιστής"), onBack)
    Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
        for (d in devices) Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(C.Surface).padding(start = 16.dp, top = 8.dp, bottom = 8.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Outlined.Computer, null, tint = if (d.online) C.Green else C.Muted)
            Column(Modifier.weight(1f).padding(horizontal = 14.dp)) {
                Text(d.peer.name, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(if (d.online) L("Ready to receive", "Έτοιμος να λάβει") else L("ShapeWalk is not open there", "Το ShapeWalk δεν είναι ανοιχτό εκεί"), color = C.Muted, style = MaterialTheme.typography.bodySmall)
            }
            RoundIcon(Icons.Outlined.Delete, L("Remove", "Αφαίρεση"), { onForget(d.peer) }, tint = C.Muted)
        }
        if (!network) Note(L("This phone is not on a Wi-Fi network.", "Το κινητό δεν είναι σε δίκτυο Wi-Fi."))
        Panel {
            Text(if (devices.isEmpty()) L("Connect with a computer", "Σύνδεση με υπολογιστή") else L("Another computer", "Άλλος υπολογιστής"), style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.height(10.dp))
            for (t in listOf(L("1. Open ShapeWalk on the computer, on the same Wi-Fi.", "1. Άνοιξε το ShapeWalk στον υπολογιστή, στο ίδιο Wi-Fi."), L("2. Press \"From the phone\" there. A QR code appears.", "2. Πάτα εκεί «Από το κινητό». Εμφανίζεται ένα QR."), L("3. Scan it with the button below.", "3. Σκάναρέ το με το κουμπί εδώ κάτω.")))
                Text(t, Modifier.padding(vertical = 3.dp), color = C.Muted)
            Spacer(Modifier.height(12.dp))
            Big(if (busy) L("Connecting...", "Σύνδεση...") else L("Scan the QR code", "Σάρωση QR"), onScan, Modifier.fillMaxWidth(), !busy, Icons.Filled.QrCodeScanner)
        }
        if (status != "") Note(status, if (failed) C.Amber else C.Green)
        Text(L("The photos go straight from the phone to the computer, encrypted. No photo goes to the internet.", "Οι φωτογραφίες πάνε κατευθείαν από το κινητό στον υπολογιστή, κρυπτογραφημένες. Καμία φωτογραφία δεν πάει στο διαδίκτυο."), color = C.Muted, style = MaterialTheme.typography.bodySmall)
        Spacer(Modifier.navigationBarsPadding())
    }
}

@Composable
fun PickComputer(devices: List<Device>, onClose: () -> Unit, onPick: (Peer) -> Unit) = AlertDialog(onClose, { TextButton(onClose) { Text(L("Cancel", "Άκυρο")) } }, title = { Text(L("Which computer?", "Σε ποιον υπολογιστή;")) },
    text = { Column { for (d in devices) TextButton({ onPick(d.peer) }, Modifier.fillMaxWidth()) { Text(d.peer.name + if (d.online) "" else L("  (not open)", "  (όχι ανοιχτός)")) } } })

// ---- settings ----

@Composable
fun SettingsScreen(language: String, version: String, onBack: () -> Unit, onLanguage: (String) -> Unit, onLog: () -> Unit) = Column(Modifier.fillMaxSize().background(C.Bg)) {
    TopBar(L("Settings", "Ρυθμίσεις"), onBack)
    Column(Modifier.padding(16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(14.dp)) {
        Panel {
            Text(L("Language", "Γλώσσα"), fontWeight = FontWeight.SemiBold)
            for ((code, name) in listOf("" to L("Like the phone", "Όπως το κινητό"), "en" to "English", "el" to "Ελληνικά"))
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable(role = Role.RadioButton) { onLanguage(code) }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) { RadioButton(language == code, { onLanguage(code) }); Text(name) }
        }
        Quiet(L("Share the error log", "Κοινοποίηση αρχείου σφαλμάτων"), onLog, Modifier.fillMaxWidth(), Icons.Outlined.BugReport)
        Text("ShapeWalk $version  ·  github.com/polemarxos/ShapeWalk", color = C.Muted, style = MaterialTheme.typography.bodySmall)
    }
}

@Composable
fun NeedCamera(onAsk: () -> Unit, onBack: () -> Unit) = Column(Modifier.fillMaxSize().background(C.Bg).systemBarsPadding().padding(24.dp), Arrangement.Center, Alignment.CenterHorizontally) {
    Icon(Icons.Filled.PhotoCamera, null, Modifier.size(56.dp), tint = C.BlueSoft)
    Spacer(Modifier.height(16.dp))
    Text(L("ShapeWalk needs the camera to photograph the object.", "Το ShapeWalk χρειάζεται την κάμερα για να φωτογραφίσει το αντικείμενο."), textAlign = TextAlign.Center)
    Spacer(Modifier.height(20.dp))
    Big(L("Allow the camera", "Να επιτρέπεται η κάμερα"), onAsk, Modifier.fillMaxWidth())
    TextButton(onBack) { Text(L("Back", "Πίσω")) }
}

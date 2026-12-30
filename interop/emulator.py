"""Device test: the emulator walks around (its gyroscope turns), takes a scan and sends it to the Windows app's code on this computer."""
import base64, json, os, re, subprocess, sys, threading, time
dll, debug, tests, out, release = sys.argv[1:6]
os.makedirs(out, exist_ok=True)
APP = "com.polemarxos.shapewalk"
adb = lambda *a: subprocess.run(["adb", *a], text=True, capture_output=True).stdout
lines = []
pc = subprocess.Popen(["dotnet", dll, "PC", out + "/pc", "45830", "loopback"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
def read():
    for l in pc.stdout: lines.append(l.strip()); print("PC:", l.strip()[:200], flush=True)
def say(s): pc.stdin.write(s + "\n"); pc.stdin.flush()
threading.Thread(target=read, daemon=True).start()
def wait(start):
    for _ in range(300):
        for l in lines:
            if l.startswith(start): return l
        time.sleep(.1)
    raise SystemExit("No " + start)
wait("READY"); say("visible on"); say("qr")
q = wait("QR ")[3 + len("SHAPEWALK1:"):]
o = json.loads(base64.urlsafe_b64decode(q + "=" * (-len(q) % 4)))
o["a"] = ["10.0.2.2"]          # this computer, as the emulator sees it
qr = "SHAPEWALK1:" + base64.urlsafe_b64encode(json.dumps(o, separators=(",", ":")).encode()).decode().rstrip("=")
adb("shell", "settings", "put", "global", "hide_error_dialogs", "1")
print(adb("install", "-r", "-g", debug), adb("install", "-r", tests))
print("sensors:", adb("emu", "sensor", "status")[:1500])
print(adb("emu", "sensor", "set", "acceleration", "0:9.81:0"), adb("emu", "sensor", "set", "gyroscope", "0:0.2:0"))
r = adb("shell", "am", "instrument", "-w", "-e", "qr", "'" + qr + "'", APP + ".test/androidx.test.runner.AndroidJUnitRunner")
print(r)
adb("pull", "/sdcard/Android/data/" + APP + "/files/", out + "/phone")
open(out + "/logcat.txt", "w").write(adb("logcat", "-d", "-v", "time"))
print(adb("shell", "run-as", APP, "cat", "files/log.txt"))
ok = "OK (" in r and "FAILURES" not in r
got = [d for d in os.listdir(out + "/pc/in") if not d.startswith(".")] if os.path.isdir(out + "/pc/in") else []
files = sorted(os.listdir(out + "/pc/in/" + got[0])) if got else []
print("arrived:", got, files)
if "scan.json" not in files or sum(f.endswith(".jpg") for f in files) < 12 or not any(f.endswith(".mp4") for f in files): ok = False

# the released build (shrunk code) opens the camera and takes photos too
adb("uninstall", APP); adb("uninstall", APP + ".test")
print(adb("install", "-r", "-g", release)); adb("logcat", "-c")
adb("shell", "am", "start", "-W", "-n", APP + "/.MainActivity"); time.sleep(6)
def tap(*names):
    for _ in range(15):
        x = adb("exec-out", "uiautomator", "dump", "/dev/tty")
        for n in names:
            m = re.search(r'(?:text|content-desc)="' + re.escape(n) + r'"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', x)
            if m:
                a, b, c, d = map(int, m.groups()); adb("shell", "input", "tap", str((a + c) // 2), str((b + d) // 2)); time.sleep(2); return True
        time.sleep(1)
    print("not found:", names); return False
ok = tap("New scan") and tap("Take photos") and tap("Start") and ok
time.sleep(25)
open(out + "/release.png", "wb").write(subprocess.run(["adb", "exec-out", "screencap", "-p"], capture_output=True).stdout)
n = adb("shell", "ls /sdcard/Android/data/" + APP + "/files/scans/*/*.jpg | wc -l").strip()
log = adb("logcat", "-d", "-v", "time"); open(out + "/logcat-release.txt", "w").write(log)
print("release photos:", n, "pid:", adb("shell", "pidof", APP).strip())
if "FATAL EXCEPTION" in log or not n.isdigit() or int(n) < 3: ok = False; print("The released build failed")
pc.kill()
sys.exit(0 if ok else 1)

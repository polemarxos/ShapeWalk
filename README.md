<img src="art/big.svg" width="96" alt="">

# ShapeWalk

Walk around an object, take photos or a video, and get a 3D model. Everything runs on your own PC.

![ShapeWalk for Windows](docs/windows-model-en.png)

<img src="docs/android-camera-en.png" width="200" alt="ShapeWalk for Android"> <img src="docs/android-home-en.png" width="200" alt="ShapeWalk for Android"> <img src="docs/android-new-en.png" width="200" alt="ShapeWalk for Android"> <img src="docs/android-scan-en.png" width="200" alt="ShapeWalk for Android">

**Download:** https://polemarxos.github.io/en/app/shapewalk/

- **Two engines, you choose:** COLMAP + OpenMVS (the usual one, fastest with NVIDIA), or Spirula Studio (NVIDIA, AMD or Intel cards).
- **Photos or a video.** From a video, the sharpest pictures are taken. Blurry photos are marked.
- **Removes the background and the table.**
- **Fix the model:** set the floor, cut with a box, keep the largest piece, close holes, smooth, undo.
- **Real size:** click two points and type the distance.
- **Save** as 3MF or STL for 3D printing, GLB, OBJ or PLY for games and 3D programs, or as a spinning MP4 video.
- Greek and English, dark and light.

## The phone app

ShapeWalk for Android (in `android`) takes the photos or the video, and the PC builds the model.

- Shows which sides are done and which are missing, and which way to go on.
- Takes a photo by itself at every small step, or one by one with the button. Shaken photos are thrown away and taken again.
- Keeps the focus, light and colours the same in all photos.
- Works for small and large objects, people, rooms, and objects on a rotating plate. Photos and videos from the gallery too.
- Sends everything to your PC over your own Wi-Fi, encrypted, where it opens as a new model. Connect them once: press
  **From the phone** on the PC and scan the QR code with the phone. The same window has a QR code
  that takes your phone to the app's download page. No photo goes to the internet.

Needs Android 10 or newer.

## Install or portable

- **ShapeWalk-Setup:** a normal installer, for you only, without an administrator.
- **ShapeWalk-win-x64.zip:** no installation. Unzip ShapeWalk in a folder of your own, with Latin letters only in its path (for example `C:\ShapeWalk`), and run
`ShapeWalk.exe`. Whatever it needs is downloaded at the first use into the `tools` folder next to it. Your models are in `projects`.
To remove the portable copy, delete its folder. The uninstaller keeps your `projects` folder. Both kinds update themselves.

Needs Windows 10 or 11 (64-bit). The 3D view uses WebView2, which is part of Windows 11 and of Microsoft Edge.

## Good photos

- 40 to 100 photos, in small steps around the object: every photo should also show what the one before it showed.
- One round low, one from higher up. The same light and the same zoom.
- Shiny, transparent and plain objects rarely come out well.
- People have to stand still. A quick video works best.

## Licence

MIT. The engines are separate programs with their own licences, see [LICENCES.txt](LICENCES.txt).

The statue in the pictures: [Buddha Dataset](https://doi.org/10.5281/zenodo.1203283) by S. Gasparini, F. Castan and Y. Lanthony (AliceVision), CC BY 4.0.

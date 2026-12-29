<p align="center"><img src="docs/logo.png" width="420" alt="Ultimate Dump Videos for iOS 2000"></p>

<p align="center"><b>Copy videos and photos from your iPhone to your PC over the cable. Free and open source, for Windows.</b><br>
<a href="../../releases/latest"><b>⬇ Download the installer</b></a> · <a href="README.md">Português</a></p>

![iPhone video list with three videos selected to copy](docs/fotos-en.png)

UDV 2000 is a free Windows program that copies videos and photos from your iPhone to your PC over the USB cable. Plug in the iPhone, browse the thumbnails, pick what you want and copy it.

## Why I made it

Getting videos from my iPhone to my PC was always a headache. Apple Devices kept syncing data all the time, exporting videos would freeze, and I had no easy way to reach my Blackmagic Camera files. I just wanted to grab my videos and start editing, so I made a program that does that.

## What it does

- Shows the videos and photos on your iPhone with thumbnail, date, length and size.
- Opens your **Blackmagic Camera** clips directly, with filters for resolution, fps and proxies.
- Copies only what you choose, to the folder you want, and verifies every file after copying.
- Never deletes or changes anything on the iPhone, and never overwrites files already on the PC.
- Mirrors the iPhone screen on the PC (picture only, no sound).
- Runs in Portuguese on Portuguese Windows and in English everywhere else.

![Blackmagic Camera clips with format and frame rate](docs/blackmagic-en.png)

## Why mirror the screen

Many YouTubers record with their phone. But when you use the rear camera, the screen faces away and you cannot see yourself. With mirroring, the picture shows up on your PC monitor: you check framing, focus and light while you record, without buying an external monitor.

![The mirroring window, with a sample picture](docs/espelhamento.png)

## Install

1. Download `UDV2000-Setup.exe` from [Releases](../../releases/latest) and open it.
2. The program has no paid digital signature, so Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.
3. When Windows asks for permission for screen mirroring, choose **Yes**. This allows only the mirroring program, and only for devices on your network.
4. If the free [Apple Devices](https://apps.microsoft.com/detail/9NP83LWLPZ9K) app is missing, the installer offers to get it from the Microsoft Store. It is what connects the iPhone to the PC over the cable.

**To copy:** plug in the iPhone, unlock it and tap **Trust**. If it does not show up, unplug the cable, wait 5 seconds and plug it back in.

**To mirror:** with the iPhone and the PC on the same Wi-Fi, click **Mirror screen**. On the iPhone, open Control Center, tap Screen Mirroring and pick the name shown in the program. Hotel and office Wi-Fi often keep devices apart; there, use the cable with Personal Hotspot on (the PC may start using mobile data).

## Tested on

64-bit Windows 11 and an iPhone 13 with iOS 27. Windows 10 (version 1903 or later) should work but has not been tested yet. There is no Mac version. Found a problem? Tell us in [Issues](../../issues).

## Code and license

Open source under the [GPL-3.0](LICENSE), with no warranty. To build it, see [docs/DESENVOLVIMENTO.md](docs/DESENVOLVIMENTO.md) (in Portuguese).

Screen mirroring was written from [UxPlay](https://github.com/FDH2/UxPlay), [playfair](https://github.com/EstebanKubata/playfair) and [pymobiledevice3](https://github.com/doronz88/pymobiledevice3). Reading the iPhone uses [Netimobiledevice](https://github.com/artehe/Netimobiledevice). Component licenses are in [licencas](licencas).

Independent project, not affiliated with Apple or Blackmagic Design. iPhone, AirPlay and Blackmagic Camera are trademarks of their owners.

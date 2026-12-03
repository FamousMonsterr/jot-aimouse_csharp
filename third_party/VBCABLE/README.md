# VB-CABLE — the virtual microphone of the «mouse as a microphone» mode

`VBCABLE_Driver_Pack46.zip` is the **original, unmodified** driver package of **VB-CABLE** by
**VB-Audio Software (Vincent Burel)**, downloaded 2026-12-03 from the author's site:

* Page: https://vb-audio.com/Cable/
* Package: https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip (1 324 680 bytes, NOV 2026)
* SHA-256: `bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90`
* Signature: `VBCABLE_Setup_x64.exe` and `vbaudio_cable64_win10.sys` are signed by
  *BUREL VINCENT Entrepreneur individuel*; the catalog `vbaudio_cable64_win10.cat` is signed by the
  *Microsoft Windows Hardware Compatibility Publisher* (the driver installs without test mode).

## Licence

VB-CABLE is a **donationware**. The author's licensing page — https://vb-audio.com/Services/licensing.htm —
allows distributing the VB-CABLE package **AS IS together with an application (freeware or commercial)**,
embedded in its installer and deployed through a silent installation, provided that the donationware model
stays applicable: the end user can clearly identify VB-CABLE as a VB-Audio application and can support the
project by a donation or by buying a licence. In a professional environment (companies, institutions) the
distributor must buy licences from VB-Audio.

As the licence asks, this is stated in the installer, in the program («О программе», «Микрофон для программ»),
in the README files and here:

> The origin of VB-CABLE: www.vb-cable.com.
> VB-CABLE is a donationware, all participations are welcome.

## How the program uses it

* The package is embedded in `AiMouseDictation.exe` as a resource (checked against the SHA-256 above when it
  is unpacked) and is unpacked to `%LOCALAPPDATA%\AiMouseDictation\driver\` only when the user asks for the
  virtual microphone.
* The vendor's own setup is started with the author's silent switches, `VBCABLE_Setup_x64.exe -i -h`, through
  `runas`: Windows asks for the administrator's permission once. Nothing is installed without that click.
* After the installation the endpoints «CABLE Input (VB-Audio Virtual Cable)» (playback) and
  «CABLE Output (VB-Audio Virtual Cable)» (recording) exist; the program plays the sound of the mouse into
  the first, other programs record it from the second.

Do not modify the package. When VB-Audio publishes a new one, replace the file, the hash
(`VirtualMicDriver.PackageSha256`) and this page together.

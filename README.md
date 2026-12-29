# Medion MD 85561 (E82001) Slide Scanner on Windows 10/11 — Native WinUSB

**Single 25 KB native Windows executable (`ScannerDiapos.exe`)** to run the **Medion MD 85561 / Life E82001** slide & negative scanner (`USB\VID_05A9&PID_1550`) on modern **Windows 10 / 11 (24H2)** with:
- **Zero VirtualBox / zero Linux VM / zero Python / zero network ports**
- **Microsoft-signed `WinUSB` driver** (**Memory Integrity / HVCI compatible!**)
- **Instant startup (`< 0.5 s`)**, **~37 MB RAM**
- **Full native 5 MP (`2592×1944`)** **3-exposure automatic HDR** (`0x18`, `0x48`, `0xf9` — **16.65× / +4 stops** dynamic range, recovers sky clouds while preserving shadows!)
- **Smooth ~33 FPS live alignment preview** (`640×480` RAW8 native mode) with toggleable thirds/crosshair/corner overlay
- **Physical button trigger** (bridge GPIO `0x22` bit 2 + non-blocking release wait + `0.6 s` anti-vibration settle delay)
- **Soft synthesized two-note crystalline chime (`E5 → B5`)** on save
- **Hot-plug safe** & **2 simple Desktop shortcuts** for non-technical users

---

## Why Not the Original Driver (or WSL2 / VirtualBox)?

| Approach | Result |
|---|---|
| **Original 2008 driver (`ov550ivx.sys` / `twn2800.ds`)** | Blocked by HVCI (Code 39). Even with HVCI off, DirectShow & TWAIN return **0 frames / blank preview** on Windows 24H2 xHCI. |
| **WSL2 + `usbipd-win`** | Stock WSL2 kernel lacks V4L2 and `gspca`; USB/IP struggles with raw high-bandwidth isochronous streams (`3×1020 B`). |
| **VirtualBox + Debian 13 (`xHCI`)** | Works reliably (archived in `legacy-virtualbox/`), **but** needs ~2 GB disk, ~2 GB RAM, and a VM resume/boot. |
| **Native Windows `WinUSB` *(this default)*** | **25 KB `.exe`, 37 MB RAM, `< 0.5 s` startup, 100% HVCI-compatible, `3500/3500` good packets, `0` errors.** |

---

## Architecture (Native `WinUSB`)

```text
[Medion MD 85561 (05a9:1550, OV534/OV550 bridge + OV5611 sensor)]
            │  USB 2.0 High-Speed (isochronous EP 0x81, 3×1020 B = 3060 B/µframe)
            ▼
[Microsoft WinUSB (winusb.sys) — signed, HVCI compatible]
            │  WinUsb_ControlTransfer + WinUsb_ReadIsochPipeAsap (4 × 32 µframes ring)
            ▼
[ScannerDiapos.exe (~25 KB, C# WinForms, zero external deps)]
  ├─ Initializes bridge & OV5611 (MQT5610RAW.set 5610MQT_str53 registers, 2592×1944)
  ├─ Polls GPIO reg 0x22 bit 2 (0xef idle → 0xeb pressed) every 40 ms
  ├─ Waits button release + 0.6 s anti-vibration settle delay
  ├─ Parses 12-byte UVC/OV534 payload headers → 5,038,848-byte Bayer BGGR8 frame
  ├─ Demosaics BGGR8 → rotates 90° CCW → gamma 1/1.75 + sat 1.15
  ├─ Saves final + raw PNGs & plays soft E5→B5 chime
  └─ Output:
       %USERPROFILE%\Pictures\Diapositives\diapo_NNN.png
       %USERPROFILE%\Pictures\Diapositives\brutes\diapo_NNN_brute.png
```

---

## Quick Start (New Windows 10/11 PC)

### 1. Bind `WinUSB` to the Scanner (one-time admin step, ~10 s)
1. Install [Zadig](https://zadig.akeo.ie/) (`winget install akeo.ie.Zadig`).
2. Plug in the scanner and launch **Zadig** as administrator.
3. **Options → List All Devices**.
4. Select **`OVT Scanner`** — verify USB ID is **`05A9` / `1550`**.
5. Choose **`WinUSB`** and click **Replace Driver**.

### 2. Build & Install `ScannerDiapos.exe` + Desktop Shortcuts
```powershell
powershell -ExecutionPolicy Bypass -File .\windows\install.ps1
```
This compiles `ScannerDiapos.exe` with Windows's built-in `.NET 4.x csc.exe`, places it in `%USERPROFILE%\MedionScanner\`, creates `%USERPROFILE%\Pictures\Diapositives\brutes\`, and creates 2 Desktop shortcuts:
- **Démarrer le scanner** — instant start, friendly French status window, hot-plug aware. Close the window to stop cleanly.
- **Mes diapositives** — opens `%USERPROFILE%\Pictures\Diapositives`.

---

## Key Hardware & Protocol Discoveries

| Topic | Finding |
|---|---|
| **USB ID** | `05a9:1550` (`FW-07.07.25 USB Camera`), OV534/OV550 bridge + **OV5611** sensor (`0x5611`). |
| **Native resolution** | `2592×1944` Bayer `BGGR8` (`5,038,848` bytes), `bAlternateSetting = 1`, `EP 0x81`, `wMaxPacketSize = 0x13fc` (`3×1020 = 3060 B/µframe`). |
| **Control protocol** | Vendor requests `bmRequestType=0x40` (write) / `0xC0` (read), `bRequest=0x01`, `wValue=0`, `wIndex=reg`, `wLength=1`. SCCB via `0xf1..0xf6`. |
| **Register tables** | Extracted from Medion's `MQT5610RAW.set` (`5610MQT_str53`), archived in `reference/MQT5610RAW.set`. |
| **Physical button** | Bridge register **`0x22` bit 2 (`0x04`)**, active-low (`0xef` idle → `0xeb` pressed). |
| **Vibration fix** | Immediate capture shifts frame by `3 px` and loses up to `8%` sharpness (`LapVar`). Waiting for button release + **`0.6 s` settle delay** locks 5 consecutive button scans to **`dx=0, dy=0`** and **`±0.05%` sharpness**. |
| **Native WinUSB perf** | `4 × 32 µframes` (`391,680 B`) overlapped ring via `WinUsb_ReadIsochPipeAsap`: **`3500/3500` good packets, `badHdr=0`, `errPkts=0`, `1177 ms`**. |
| **33 FPS live preview** | `MQT5610RAW.set` (`5610MQT_str61`) `640×480` RAW8 (`307,200 B`) measured at **`33.2 FPS`**. Switches automatically to `2592×1944` on button press. |
| **Auto HDR bracketing** | Fixed `0x10=0xf9` blew out bright skies (and bare LED clips even at `0x18`: `0x04=84.5`, `0x08=185.8`, `0x10=254.9`). Adaptive 3-exposure bracketing chosen from live preview brightness (**very bright:** `0x05, 0x12, 0x42`; **bright:** `0x0b, 0x26, 0x88`; **normal/dark:** `0x18, 0x48, 0xf9`) with center-crop luminance/WB, exposure-aware `key` (prevents both washed-out bright slides and glowing-beige dark slides), and persistent 5-digit (`D5`) recursive numbering (`counter.txt`). |

---

## Repository Contents

```text
medion-md85561-scanner/
├── README.md                          # Complete documentation (native WinUSB default)
├── AGENTS.md                          # Actionable runbook for AI agents
├── windows/
│   ├── ScannerDiapos.cs               # Single-file native WinUSB GUI + capture + demosaic + chime
│   ├── process_slide.cs               # Standalone demosaicer (kept for batch/offline use)
│   └── install.ps1                    # One-command installer & shortcut creator
├── native-winusb/
│   └── native_probe.cs                # Minimal CLI WinUSB probe & single-shot capture tool
├── legacy-virtualbox/
│   └── ScannerDiapos_vbox.cs          # Previous VirtualBox GUI (fallback)
├── linux/
│   ├── btn_daemon.py                  # Linux GPIO 0x22 button daemon (VirtualBox fallback)
│   ├── patch_ov534_9.py               # Deterministic Linux v6.12 ov534_9.c patch for OV5611
│   ├── build_module.sh                # Rebuilds gspca_ov534_9.ko
│   ├── Makefile
│   └── prebuilt/gspca_ov534_9.ko      # Prebuilt for Debian 13.8.0 (6.12.117+deb13-amd64)
└── reference/
    ├── ovt_windows_notes.md           # Legacy 2008 Windows driver diagnostics
    └── MQT5610RAW.set                 # Original OV5610/OV5611 register init table
```

Re-enable Windows **Memory Integrity (HVCI)** if it was turned off — native `WinUSB` works cleanly with it enabled!

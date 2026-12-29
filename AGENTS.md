# AGENTS.md — Runbook for AI Agents

This runbook lets an AI coding agent install and verify the **Medion MD 85561 / E82001** (`USB\VID_05A9&PID_1550`) slide scanner on any Windows 10/11 PC using the **native user-mode `WinUSB` driver** (no VirtualBox, no Linux VM, HVCI-compatible).

## Primary Method: Native Windows `WinUSB` (Recommended)

### Why
- Single **~54 KB** `ScannerDiapos.exe`, **~48 MB RAM**, **instant startup (`< 0.5 s`)**.
- Verified on hardware (Windows 10 IoT Enterprise LTSC 2024 `24H2`, Intel USB 3.1 xHCI):
  - `Sensor ID: 0x5611`, `reg(0x22)=0xef`
  - `Pipe[1]: id=0x81 type=1 maxPkt=0x13fc interval=1 bytesPerInterval=3060`
  - `FRAME COMPLETE #1 len=5038848` in `1177 ms` | `nonEmptyPkts=3500 good=3500 badHdr=0 errPkts=0 lastErr=0x00000000`
- Works with Windows **Memory Integrity (HVCI) ENABLED**.

### Do NOT waste time on these dead ends
- Original 2008 Windows driver (`ov550ivx.sys` / `twn2800.ds` / ArcSoft PhotoImpression 6): Code 39 with HVCI on; **0 frames / blank preview** even with HVCI off.
- WSL2 + `usbipd-win`: stock kernel lacks V4L2/`gspca` and USB/IP struggles with raw `3×1020 B` ISOC.
- Windows 7 ISO search: Microsoft no longer distributes them.

### Installation Steps
1. Verify scanner is connected (`pnputil /enum-devices /connected` shows `VID_05A9&PID_1550`).
2. **One-time admin driver binding (`WinUSB`):**
   - Install Zadig (`winget install --id akeo.ie.Zadig -e`).
   - User opens Zadig (UAC required) → **Options → List All Devices** → select **`OVT Scanner` (`05A9 1550`)** → target **`WinUSB`** → **Replace Driver**.
   - Verify with `pnputil /enum-devices /connected`: device class becomes `USBDevice` (`Status: Started`).
3. Run installer from repo root:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\windows\install.ps1
   ```
   This compiles `windows/ScannerDiapos.cs` (C# 5 compatible with .NET 4.x `csc.exe`, `/platform:x64 /target:winexe /codepage:65001`) into `%USERPROFILE%\MedionScanner\ScannerDiapos.exe`, creates `%USERPROFILE%\Pictures\Diapositives\brutes\`, and creates 2 Desktop shortcuts (`Démarrer le scanner` and `Mes diapositives`).
4. **Verify capture via CLI probe (optional):**
   Compile and run `native-winusb/native_probe.cs` — expect `Sensor ID: 0x5611`, `FRAME COMPLETE #1 len=5038848`, `badHdr=0 errPkts=0`.
5. **Verify GUI + physical button:**
   Launch `ScannerDiapos.exe` (status turns green **`✓ Scanner prêt !`**). Press the scanner's physical button once → release → `0.25 s` settle + OV5611 `F#1` startup (~0.85 s) → pipelined 3-exp HDR (`~3.55 s`) → parallel merge/save (`~0.64 s`) → soft `E5→B5` chime → `diapo_00001.png` and `brutes\diapo_00001_brute.png` appear.

### Critical Implementation Details (do not break!)
- **C# 5 compiler compatibility:** `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` is C# 5. Do not use `=>` expression-bodied members, string interpolation `$"..."`, or null-conditional `?.`.
- **High-bandwidth ISOC sizing:** `wMaxPacketSize = 0x13fc` means `1020 * (2+1) = 3060 bytes/interval`. `WinUsb_RegisterIsochBuffer` + `WinUsb_ReadIsochPipeAsap` uses **4 overlapped transfers × 32 microframes** (`391,680 B` ring). Keep `pktsPerXfer` a multiple of 8 microframes.
- **Registry GUID lookup:** `ScannerDiapos.cs` reads `DeviceInterfaceGUIDs` (or `DeviceInterfaceGUID`) automatically from `HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_05A9&PID_1550\*\Device Parameters`, so it works regardless of the GUID Zadig generated.
- **Anti-vibration delay:** `0.6 s` after physical button release on `reg 0x22` bit 2 (`0xef → 0xeb`) eliminates the 3 px shift / −8% sharpness drop caused by pressing the housing.
- **Orientation:** `SaveUprightPng` writes 90° CCW directly (no `RotateFlip`). Adjust if horizontal or mirrored.
- **Persistent 5-digit counter:** `counter.txt` next to `ScannerDiapos.exe` combined with a recursive scan of `Diapositives` (all subfolders + `brutes\`) using `^diapo_(\d+)(?:_brute)?\.png$` and `D5` output (`diapo_00001.png`). Never overwrites existing slides even when sorted into subfolders.
- **Adaptive 3-exp HDR:** Bare LED saturates at `0x10=0x10` (`0x04=84.5`, `0x08=185.8`, `0x10=254.9`). Live preview selects `{0x05,0x12,0x42}` (very bright), `{0x0b,0x26,0x88}` (bright), or `{0x18,0x48,0xf9}` (normal/dark). `SaveHdrAndRaw` computes ratios/WB/percentiles strictly on the center crop, floors `whitePt` at `255 * exp[2]/249` (keeps dark slides dark), and adapts Reinhard `keyFactor` (`0.22..0.44`) from `median/whitePt`.
- **Reliability & safety:** `IsochRing` bounds-checks packet descriptors and drains aborted overlapped transfers before freeing native buffers; `OnButtonPoll` tolerates up to 2 transient `reg 0x22` glitches before setting `deviceLost` (never disposes mid-stream); `CaptureHdrBracket` verifies ascending frame averages; PNGs and `counter.txt` are written atomically via `.tmp` + `File.Replace`; `FormClosing` waits briefly for active saves and LED shutdown; errors log to rolling `scanner.log` (200 KB cap).
- **Sensor dust removal (`DustRemover`):** Optional 1-click *Calibrer poussières* captures 1 empty-backlight 5 MP frame at `0x10=0x06` into `dust_flat.bin` (local to the machine — never commit it!). Uses local 70th-percentile background (ignores LED vignetting), rejects slides left inside, applies clamped flat-field correction (`0.78 <= t < 0.93`, max `1.18×`) + harmonic Laplacian inpainting (`t < 0.86`, `4 px` dilation, 120 passes) on the final HDR image only (`brutes\` untouched).

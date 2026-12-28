# AGENTS.md — Runbook for AI Agents

This runbook lets an AI coding agent install and verify the **Medion MD 85561 / E82001** (`USB\VID_05A9&PID_1550`) slide scanner on any Windows 10/11 PC using the **native user-mode `WinUSB` driver** (no VirtualBox, no Linux VM, HVCI-compatible).

## Method: Native Windows `WinUSB`

### Why
- Single **~38 KB** `ScannerDiapos.exe`, **~45 MB RAM**, **instant startup (`< 0.5 s`)**.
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
1. Verify the scanner is connected (`pnputil /enum-devices /connected` shows `VID_05A9&PID_1550`).
2. **One-time admin driver binding (`WinUSB`):**
   - Install Zadig (`winget install --id akeo.ie.Zadig -e`).
   - User opens Zadig (UAC required) → **Options → List All Devices** → select **`OVT Scanner` (`05A9 1550`)** → target **`WinUSB`** → **Replace Driver**.
   - Verify with `pnputil /enum-devices /connected`: device class becomes `USBDevice` (`Status: Started`).
3. Run the installer from the repository root:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\windows\install.ps1
   ```
   This compiles `windows/ScannerDiapos.cs` (C# 5 compatible with .NET 4.x `csc.exe`, `/platform:x64 /target:winexe /codepage:65001`) into `%USERPROFILE%\MedionScanner\ScannerDiapos.exe`, creates `%USERPROFILE%\Pictures\Diapositives\brutes\`, and creates 2 Desktop shortcuts (`Démarrer le scanner` and `Mes diapositives`).
4. **Verify capture via CLI probe (optional):**
   Compile and run `native-winusb/native_probe.cs`:
   ```powershell
   & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:exe /codepage:65001 /optimize+ /r:System.Drawing.dll /out:native_probe.exe .\native-winusb\native_probe.cs
   .\native_probe.exe diapo_native.png
   ```
   Expect `Sensor ID: 0x5611`, `FRAME COMPLETE #1 len=5038848`, `badHdr=0 errPkts=0`.
5. **Verify GUI + physical button:**
   Launch `ScannerDiapos.exe` (status turns green **`✓ Scanner prêt !`**). Press the scanner's physical button once → release → `0.6 s` settle delay → soft `E5→B5` chime → `diapo_NNN.png` and `brutes\diapo_NNN_brute.png` appear.

### Critical Implementation Details (do not break!)

- **C# 5 compiler compatibility:** `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` is C# 5. Do not use `=>` expression-bodied members, string interpolation `$"..."`, or null-conditional `?.`.
- **High-bandwidth ISOC sizing:** `wMaxPacketSize = 0x13fc` means `1020 * (2+1) = 3060 bytes/interval`. `WinUsb_RegisterIsochBuffer` + `WinUsb_ReadIsochPipeAsap` uses **4 overlapped transfers × 32 microframes** (`391,680 B` ring). Keep `pktsPerXfer` a multiple of 8 microframes.
- **Registry GUID lookup:** `ScannerDiapos.cs` reads `DeviceInterfaceGUIDs` (or `DeviceInterfaceGUID`) automatically from `HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_05A9&PID_1550\*\Device Parameters`, so it works regardless of the GUID Zadig generated.
- **Anti-vibration delay:** `0.6 s` after physical button release on `reg 0x22` bit 2 (`0xef → 0xeb`) eliminates the 3 px shift / −8% sharpness drop caused by pressing the housing. The delay runs in parallel with the switch to 5 MP mode.
- **HDR stream:** use one continuous 5 MP isochronous stream and change exposure register `0x10` on the fly (`0x18`, `0x48`, `0xf9`). Do **not** call `WinUsb_AbortPipe` between exposures — it wedges the `usbxhci.sys` stream.
- **Orientation:** `RotateFlipType.Rotate270FlipNone` (90° CCW) matches vertical slides. Adjust if horizontal or mirrored.
- **Output folders:** `%USERPROFILE%\Pictures\Diapositives\` for final HDR PNGs and `...\brutes\` for raw `0xf9` demosaiced frames.

### Hardware Reference

- USB `05a9:1550`, bridge OV534/OV550, sensor **OV5611** (`0x5611`), native `2592×1944` BGGR8 (`5,038,848` bytes).
- Preview mode `640×480` RAW8 (`307,200` bytes) from the `5610MQT_str61` register set.
- Full-res mode from the `5610MQT_str53` register set.
- Button: bridge register `0x22` bit 2, active-low.
- Legacy 2008 driver diagnostics: `reference/ovt_windows_notes.md`.

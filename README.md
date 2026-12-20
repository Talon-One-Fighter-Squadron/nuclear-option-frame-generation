# Frame Generation for Nuclear Option

[**Download v0.6.4 for Windows x64**](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/download/v0.6.4/NuclearOption-FrameGeneration-0.6.4-win-x64.zip) · [Release notes](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/tag/v0.6.4) · [Previous version](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/tag/v0.6.3)

Adds DLSS 4.5, NVIDIA Reflex, Multi Frame Generation and FSR 3.1 to **Settings → Graphics**. If Nuclear Option is CPU-limited, start with **Super Resolution off** and **Frame Generation on**. You keep native resolution and the GPU fills in frames between simulation updates. Controls and physics still run at the base frame rate.

**New in v0.6.4** — When DLSS or FSR upscales the scene on DirectX 12, the mod saves the scenery before the cockpit draws. This addresses a case where the sky and terrain could turn black while the cockpit and HUD stayed visible.

## Install or update

1. Close Nuclear Option. Back up your current mod if you're upgrading. Download [NuclearOption-FrameGeneration-0.6.4-win-x64.zip](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/download/v0.6.4/NuclearOption-FrameGeneration-0.6.4-win-x64.zip) and choose **Extract All** into a new folder. The GitHub source archives contain code only.
2. Double-click **Setup.cmd** in the extracted folder. Press **D** for DLSS plus FSR or **F** for FSR only.
3. Select **NuclearOption.exe** if prompted. In Steam, right-click Nuclear Option and choose **Manage → Browse local files** to find it. Wait for **Installation verified**.
4. In Steam, right-click **Nuclear Option → Properties → General**. Under **Launch Options**, choose **Selected Launch Option** using the table below. Remove any conflicting renderer flags from the text box. No typed flag is needed.
5. Start the game. For a **first Vulkan install**, reach the main menu, exit and launch Vulkan again. Unity reads the graphics plug-in setting on startup.
6. Open **Settings → Graphics** and scroll down. Turn on **Frame Generation** separately from Super Resolution. Restart the game after changing providers. F8 stays available for command mode.

| Feature | Steam launch option | GPU |
| --- | --- | --- |
| FSR 3.1 upscaling and FSR 2× frame generation | Play Nuclear Option (Vulkan) | Compatible Radeon and GeForce GPUs, including RTX 20 and 30 series |
| DLSS Super Resolution, DLAA and Reflex | Play Nuclear Option (DirectX 12) | Supported GeForce RTX GPUs |
| DLSS Frame Generation 2× | Play Nuclear Option (DirectX 12) | RTX 40 and 50 series |
| DLSS Multi Frame Generation | Play Nuclear Option (DirectX 12) | RTX 50 series, up to 6× depending on driver support |

DirectX 11 is unsupported. FSR also works on compatible DX12 setups. For the Vulkan cockpit fixes choose **Vulkan**.

**Upgrading from v0.6.3 or earlier** — run the full installer to keep the plug-in and graphics bridges in sync. Setup keeps your mod settings and existing BepInEx 5 installation. It stops if the shared loader is incomplete or incompatible. Choosing **F** leaves previous NVIDIA files in place.

## In the cockpit

- **Native Instruments** keeps cockpit displays at full resolution during upscaling. Switch it off to upscale the cockpit and scenery together. Both modes use combined depth and motion for Vulkan frame generation.
- **Show FPS While Flying** shows the game frame rate. On Vulkan it also shows FSR interpolation calls and presentations per second. Your display's refresh rate limits how many presentations you see.
- **NVIDIA Presets** offers Maximum Fidelity (DLAA and 2×), Balanced Fidelity (Quality and 2×), and Maximum Performance (Balanced and up to 4×). You can change the multiplier separately.
- **DLSS Model** requests K for DLAA, Quality and Balanced, M for Performance and L for Ultra Performance by default. DLSS 4.5 requests M except for Ultra Performance, which uses L. The driver can override the request.
- **NVIDIA Reflex** offers On and On + Boost. **Limit FPS to Monitor Refresh** uses Reflex pacing on supported configurations.

### What was checked

**RTX 5080, v0.6.4** — The v0.6.3 DirectX 12 build lost the sky and terrain in Quality mode with DLSS and FSR, with frame generation both off and on. The cockpit and HUD stayed visible. The v0.6.4 flight captures showed scenery again in the same tests.

The release DLLs were tested in a 450-knot Ifrit turn at 2560 × 1440. The 46 checks covered the following settings.

| Renderer | Super Resolution | Frame generation |
| --- | --- | --- |
| DirectX 12, DLSS | Off, DLAA, Quality, Balanced, Performance, Ultra Performance | Off and 2× for each, plus 3× to 6× in Quality |
| DirectX 12, FSR | Off, Native AA, Quality, Balanced, Performance, Ultra Performance | Off and 2× for each |
| Vulkan, FSR | Off, Native AA, Quality, Balanced, Performance, Ultra Performance | Off and 2× for each |

Each row also includes two extra Quality checks with Native Instruments disabled, with generation off and at 2×. The checks used cockpit screenshots and presentation counters. They cover the black scenery issue on this test card. The RTX 5070 Ti still needs independent confirmation.

**Vulkan, v0.6.3** — Two single-player Ifrit flights started at 450 knots in Nuclear Option 0.35.2 on a Radeon RX 7900 XT at 2560 × 1440 using Vulkan. Each flight covered native resolution, Quality with Native Instruments on, Quality with it off, and a return to native resolution. Sky and terrain were visible in both Quality modes.

Across 1,731 sampled frames, the renderer recorded 1,731 cockpit motion merges. The game averaged 71.9 rendered frames/s and Vulkan reported 143.7 presentations/s. Median base frame time was 13.91 ms and the 95th percentile was 14.90 ms. These counters measure renderer activity. They can't establish monitor scanout timing or rule out ghosting.

The v0.6.3 Windows release was rebuilt from the source used for these flights.

**Known issue** — A faint line can appear above the Mercator's dash in hard turns at 6×. Try 2× if it's distracting.

## What setup downloads

Setup is a plain Windows command file. It uses Windows PowerShell, .NET and the Windows copy of curl. It checks the files against the release manifest and verifies each download’s SHA-256 before opening the archive. It does not request administrator access or change Windows security settings. The community mod and its two graphics bridges are unsigned.

- A clean installation uses [BepInEx 5.4.23.5 for Windows x64](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip) from the [BepInEx release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5).
- **D** obtains [Streamline 2.14.16 for Windows](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip) from [NVIDIA’s release](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.16) if the matching runtime is missing or incomplete. The download is about 276 MB. NVIDIA’s own terms apply. No NVIDIA DLLs are distributed in the mod ZIP.
- The signed AMD runtime from [FidelityFX SDK 2.4.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/releases/tag/v2.4.0) is included.

For an offline install, place the original dependency ZIPs above next to `Setup.cmd` without renaming or extracting them. Leave the mod’s two folders and `ModFiles.sha256` beside the script. If you prefer to check the mod ZIP first, compare `Get-FileHash` in PowerShell with the SHA-256 on the release page.

<details>
<summary>Manual installation</summary>

1. On a clean game, extract the BepInEx archive beside `NuclearOption.exe`. Check for `winhttp.dll` and `doorstop_config.ini` beside the game executable.
2. Copy the mod ZIP’s **BepInEx** and **NuclearOption_Data** folders into that same game folder. Merge both folders and replace older mod files. A plugins-only install misses the preloader and the two graphics bridges.
3. For NVIDIA features, open the Streamline ZIP linked above. Copy the following files directly from **bin/x64/** to **BepInEx/plugins/NuclearOptionDLSS/Runtime/**. Use the production files from that folder together.

```text
nvngx_dlss.dll
nvngx_dlssg.dll
sl.common.dll
sl.dlss.dll
sl.dlss_g.dll
sl.interposer.dll
sl.pcl.dll
sl.reflex.dll
nvngx_dlss.license.txt
reflex.license.txt
```

4. Choose the Steam launch option above and enable the features you want under **Settings → Graphics**.

</details>

## Troubleshooting

**Vulkan image or motion problems** — enable **Show FPS While Flying**, return to the cockpit and fly for a few seconds with frame generation on. Look for `Vulkan FSR window` in `BepInEx/LogOutput.log`. Each interval lists base frame times, cockpit merges, generated frames and presentations. Check `BepInEx/NuclearVulkan.log` for fallback messages. When reporting an issue, include your GPU, driver, launch option, aircraft, and whether Native Instruments was on. Redact usernames and paths.

**GfxPluginNuclearFSR or “unknown assembly”** — check `NuclearOption_Data/Plugins/x86_64/GfxPluginNuclearFSR.dll`. This is the mod’s Unity Vulkan bridge. The AMD DLLs in Runtime serve a different purpose. Extract a fresh copy of the whole release and run setup. If Windows blocked a file, check Protection History for the exact filename and compare the ZIP hash. Avoid third-party DLL sites and don’t disable antivirus. A verified file can still be blocked by local application control.

**DLSS missing** — run setup again with **D** and choose DirectX 12 in Steam. Check for `NuclearOption_Data/Plugins/x86_64/NuclearDLSSBridge.dll` and `BepInEx/plugins/NuclearOptionDLSS/Runtime/sl.interposer.dll`. If the existing configuration selects FSR, switch the provider in Graphics and restart. Installing the files cannot enable unsupported hardware.

**No controls or stuck at the logo** — check the game version, renderer and `BepInEx/LogOutput.log`. Also see `BepInEx/DLSS-Presentation.log` and `BepInEx/sl.log`. If startup hangs, close the game and retry. If it persists, follow the removal steps below. When reporting an issue, include the GPU, renderer, version and relevant error lines. Remove private paths and account names first.

## Rollback or removal

To roll back, close the game and run the [v0.6.3 installer](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/tag/v0.6.3) using the same D or F option. Always replace both mod folders together.

To uninstall, close the game. If present, remove only the line `xrsdk-pre-init-library=GfxPluginNuclearFSR` from `NuclearOption_Data/boot.config`. Remove these mod paths and leave other plug-ins and BepInEx alone.

```text
BepInEx/plugins/NuclearOptionDLSS/
BepInEx/patchers/NuclearOptionDLSS/
NuclearOption_Data/Plugins/x86_64/NuclearDLSSBridge.dll
NuclearOption_Data/Plugins/x86_64/GfxPluginNuclearFSR.dll
```

Keep `BepInEx/config/local.nuclearoption.dlss.cfg` to preserve your settings. If you extracted directly into the game folder, you can also remove this release’s `Setup.cmd` and `ModFiles.sha256`.

## Build from source (developers only)

Use Visual Studio x64 C++ build tools, the Windows SDK with fxc, .NET SDK, Nuclear Option's managed assemblies, and BepInEx 5. For the Vulkan shaders, install Vulkan SDK glslc on PATH or add `-Glslang <path-to-glslang.exe>` to the build command. The release used [Khronos glslang 16.7.0](https://github.com/KhronosGroup/glslang/releases/tag/16.7.0). See the [dependency notes](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/blob/v0.6.4/notices/README.md).

```powershell
.\Build.ps1 -Game $game -Sdk $streamline -UnityHeaders $unityHeaders -MinHook $minHook -FsrSdk $fsrSdk -VulkanHeaders $vulkanHeaders
.\credits\Build.ps1 -Game $game
.\Pack.ps1
```

The original code is available under the [MIT license](LICENSE). Third-party components retain their own terms. This is an unofficial community mod. Nuclear Option belongs to Shockfront Studios. DLSS, Reflex and Streamline are developed by NVIDIA. FidelityFX is developed by AMD.

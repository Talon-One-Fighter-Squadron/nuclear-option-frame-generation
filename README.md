# Frame Generation for Nuclear Option

[Download the Windows x64 mod](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases/latest) · [Changelog](https://github.com/Talon-One-Fighter-Squadron/nuclear-option-frame-generation/releases)

Adds DLSS, Reflex, Multi Frame Generation and FSR 3.1 to **Settings → Graphics**. You can use frame generation at native resolution. If the CPU is limiting your frame rate, start with **Super Resolution off** and **Frame Generation on**. The additional frames smooth out motion. The simulation and controls still run at the base frame rate.

## Install or update

1. Close Nuclear Option. On the release page, download **NuclearOption-FrameGeneration-0.6.2-win-x64.zip** under **Assets**. Use **Extract All** in a new folder.
2. Open the extracted folder and double-click **Setup.cmd**. Press **D** for DLSS plus FSR or **F** for FSR only.
3. Select **NuclearOption.exe** when prompted. To find it, right-click the game in Steam and choose **Manage → Browse local files**. Wait for **Installation verified**.
4. In Steam, right-click **Nuclear Option → Properties → General**. Under **Launch Options**, use **Selected Launch Option** to choose the renderer below. Remove conflicting graphics flags in the text box. You don’t need to type a flag.
5. Start the game. Open **Settings → Graphics** and scroll to the mod controls. Turn on **Frame Generation** separately. Restart after changing the frame generation provider. F8 stays available for the game’s command mode.

| What you want | Steam selection | Hardware |
| --- | --- | --- |
| DLSS Super Resolution, DLAA or Reflex | Play Nuclear Option (DirectX 12) | Supported GeForce RTX cards |
| DLSS Frame Generation 2× | Play Nuclear Option (DirectX 12) | Supported RTX 40 and 50 cards |
| DLSS Multi Frame Generation | Play Nuclear Option (DirectX 12) | Supported RTX 50 cards. The driver determines available multipliers up to 6× |
| FSR 3.1 or FSR 2× | Play Nuclear Option (Vulkan) | Compatible GPUs including Radeon and RTX 20/30 |

**First Vulkan launch** — reach the main menu, exit and launch Vulkan again. Unity reads the startup plug-in setting before the game opens. FSR is also available on compatible DX12 configurations. The Steam default DirectX 11 mode cannot run this mod.

Setup installs the mod’s plug-in, preloader and both native graphics bridges. It keeps the mod config and an existing BepInEx 5 installation. If a shared loader looks incomplete or incompatible, setup stops. Back up your current mod before upgrading. Choosing F leaves previously installed NVIDIA files in place.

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

**GfxPluginNuclearFSR or “unknown assembly”** — check `NuclearOption_Data/Plugins/x86_64/GfxPluginNuclearFSR.dll`. This is the mod’s Unity Vulkan bridge. The AMD DLLs in Runtime serve a different purpose. Extract a fresh copy of the whole release and run setup. If Windows blocked a file, check Protection History for the exact filename and compare the ZIP hash. Avoid third-party DLL sites and don’t disable antivirus. A verified file can still be blocked by local application control.

**DLSS missing** — run setup again with **D** and choose DirectX 12 in Steam. Check for `NuclearOption_Data/Plugins/x86_64/NuclearDLSSBridge.dll` and `BepInEx/plugins/NuclearOptionDLSS/Runtime/sl.interposer.dll`. If the existing configuration selects FSR, switch the provider in Graphics and restart. Installing the files cannot enable unsupported hardware.

**No controls or stuck at the logo** — check the game version, renderer and `BepInEx/LogOutput.log`. Also see `BepInEx/DLSS-Presentation.log` and `BepInEx/sl.log`. If startup hangs, close the game and retry. If it persists, follow the removal steps below. When reporting an issue, include the GPU, renderer, version and relevant error lines. Remove private paths and account names first.

## Graphics settings

For the highest image quality, try **Maximum Fidelity** for DLAA with 2× generation. **Balanced Fidelity** uses DLSS Quality with 2×. **Maximum Performance** uses Balanced and requests up to 4×. The presets use Reflex and leave sharpening off. You can change the multiplier separately.

- **Native Instruments** draws cockpit geometry over the reconstructed world on DX12. An early depth pass helps keep the panel and canopy aligned with their motion vectors when MSAA is active.
- **DLSS Model** normally requests K for DLAA, Quality and Balanced, M for Performance and L for Ultra Performance. Selecting DLSS 4.5 requests M except for Ultra Performance, which uses L. The driver can override the request.
- **Reflex** offers On and On + Boost. **Limit FPS to Monitor Refresh** requests pacing through Reflex. **Show FPS While Flying** reports game frames and NVIDIA presents. The display’s refresh rate still limits what you see.
- **Render Diagnostics** shows motion, depth, HUD-less color, the UI mask or status on DX12. Generation pauses in the background, on pause, during settings changes and at sustained low frame rates.

## Compatibility and removal

The latest cockpit changes target the Unity 6000.3.28f1 update. On DX12, both DLSS and FSR frame generation use combined cockpit and world motion vectors. Vulkan FSR uses the world camera’s motion vectors. This build also fixes a Vulkan crash when Unity changes resolution after startup.

Flight checks used an RTX 5080 with DX12 and Vulkan. Radeon hardware and older RTX cards still need independent testing. A faint line can appear above the Mercator’s dash during hard turns at 6×. Try 2× if it’s distracting.

To uninstall, close the game. If present, remove only the line `xrsdk-pre-init-library=GfxPluginNuclearFSR` from `NuclearOption_Data/boot.config`. Remove these mod paths and leave other plug-ins and BepInEx alone.

```text
BepInEx/plugins/NuclearOptionDLSS/
BepInEx/patchers/NuclearOptionDLSS/
NuclearOption_Data/Plugins/x86_64/NuclearDLSSBridge.dll
NuclearOption_Data/Plugins/x86_64/GfxPluginNuclearFSR.dll
```

Keep `BepInEx/config/local.nuclearoption.dlss.cfg` to preserve your settings. If you extracted directly into the game folder, you can also remove this release’s `Setup.cmd` and `ModFiles.sha256`.

## Build

Use Visual Studio x64 C++ build tools, Windows SDK fxc, .NET SDK, game assemblies and BepInEx 5. The [dependency notes](notices/README.md) list the upstream projects and versions. Supply the game directory, Streamline SDK, Unity native API headers, MinHook x64 package, FidelityFX SDK and Vulkan include directory.

```powershell
.\Build.ps1 -Game $game -Sdk $streamline -UnityHeaders $unityHeaders -MinHook $minHook -FsrSdk $fsrSdk -VulkanHeaders $vulkanHeaders
.\credits\Build.ps1 -Game $game
.\Pack.ps1
```

The original code is available under the [MIT license](LICENSE). Third-party components retain their own terms. This is an unofficial community mod. Nuclear Option belongs to Shockfront Studios. DLSS, Reflex and Streamline are developed by NVIDIA. FidelityFX is developed by AMD.

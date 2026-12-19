@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "root=%~dp0"
set "mode=%~1"
set "destination=%~2"
echo Nuclear Option 0.6.3 - graphics mod setup
echo Close the game first. Select NuclearOption.exe if prompted.
echo Setup installs BepInEx 5 x64 from GitHub if needed.
echo D also gets NVIDIA Streamline 2.14.16 directly from NVIDIA's GitHub.
echo See the README for licenses, download links and manual installation.
if /i "%mode%"=="DLSS" goto run
if /i "%mode%"=="FSR" goto run
if defined mode exit /b 2
set "interactive=yes"
"%SystemRoot%\System32\choice.exe" /c DFX /n /m "[D] DLSS and FSR    [F] FSR only    [X] Cancel  "
if errorlevel 3 exit /b 2
if not errorlevel 1 exit /b 2
if errorlevel 2 (set "mode=FSR") else (set "mode=DLSS")
:run
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -STA -Command ^
  "$ErrorActionPreference='Stop'; $src=$env:root; $g=$env:destination; $dlss=$env:mode -eq 'DLSS';" ^
  "$plug='BepInEx/plugins/NuclearOptionDLSS'; $rt=$plug+'/Runtime'; $tempDir=Join-Path $env:TEMP ([Guid]::NewGuid().ToString('N'));" ^
  "function Digest($p){$h=[Security.Cryptography.SHA256]::Create(); $s=[IO.File]::OpenRead($p);try{return [BitConverter]::ToString($h.ComputeHash($s)).Replace('-','')}finally{$s.Dispose();$h.Dispose()}};" ^
  "function MatchesFile($p,$h){return ([IO.File]::Exists($p) -and (Digest $p) -eq $h)};" ^
  "function ReadList($p){$map=@{}; foreach($line in [IO.File]::ReadAllLines($p)){" ^
  " if($line -notmatch '^([A-F0-9]{64})  ([A-Z0-9_./-]+)$' -or $line.Contains('..')){throw 'Invalid file list. Extract the entire release ZIP again.'};" ^
  " $map.Add($Matches[2],$Matches[1])}; return $map};" ^
  "function Archive($url,$hash){" ^
  " $name=[IO.Path]::GetFileName($url); $zip=Join-Path $src $name;" ^
  " if(![IO.File]::Exists($zip)){ $zip=Join-Path $tempDir $name; Write-Host Downloading $url;" ^
  " & ($env:SystemRoot+'\System32\curl.exe') -q --fail --location --proto '=https' --proto-redir '=https' --retry 2 --progress-bar --output $zip $url;" ^
  " if($LASTEXITCODE){throw ('Download failed. Put the official '+$name+' next to Setup.cmd and retry.')} };" ^
  " if(!(MatchesFile $zip $hash)){throw ('Checksum mismatch. Do not use '+$name)}; return [IO.Compression.ZipFile]::OpenRead($zip)};" ^
  "try {if(![Environment]::Is64BitOperatingSystem){throw '64-bit Windows is required.'};" ^
  " if(!$g -and [IO.File]::Exists($src+'NuclearOption.exe')){$g=$src};" ^
  " if(!$g){Add-Type -AssemblyName System.Windows.Forms; $pick=New-Object Windows.Forms.OpenFileDialog;" ^
  " $pick.Title='Select NuclearOption.exe in your Steam game folder'; $pick.Filter='Nuclear Option|NuclearOption.exe';" ^
  " if($pick.ShowDialog() -ne 'OK'){exit 2}; $g=[IO.Path]::GetDirectoryName($pick.FileName)};" ^
  " $g=[IO.Path]::GetFullPath($g); if(![IO.File]::Exists($g+'/NuclearOption.exe') -or ![IO.Directory]::Exists($g+'/NuclearOption_Data/Managed')){throw 'Choose the game folder containing NuclearOption.exe.'};" ^
  " foreach($p in Get-Process -Name NuclearOption -ErrorAction SilentlyContinue){if(!$p.Path -or $p.Path -eq [IO.Path]::Combine($g,'NuclearOption.exe')){throw 'Close Nuclear Option first.'}};" ^
  " Write-Host Verifying mod files for $g; $files=ReadList ($src+'ModFiles.sha256');" ^
  " if($files.Count -ne 23){throw 'Incomplete mod. Download the win-x64 ZIP from Releases.'};" ^
  " foreach($f in $files.Keys){if($f -notmatch '^(BepInEx/(patchers/NuclearOptionDLSS|plugins/NuclearOptionDLSS)/|NuclearOption_Data/Plugins/x86_64/(NuclearDLSSBridge|GfxPluginNuclearFSR)\.dll$)' -or !(MatchesFile ($src+$f) $files[$f])){throw ('Missing or changed file. Extract a fresh ZIP and check Windows Security. '+$f)}};" ^
  " $deps=ReadList ($src+$plug+'/NVIDIA.sha256'); if($deps.Count -ne 10){throw 'Incomplete NVIDIA list'};" ^
  " $need=$false;foreach($f in $deps.Keys){if($f.Contains('/')){throw 'Invalid name'};if($dlss -and !(MatchesFile ($g+'/'+$rt+'/'+$f) $deps[$f])){$need=$true}};" ^
  " $loader=![IO.File]::Exists($g+'/winhttp.dll'); $core=$g+'/BepInEx/core/BepInEx.dll';" ^
  " if($loader -and ([IO.Directory]::Exists($g+'/BepInEx/core') -or [IO.File]::Exists($g+'/doorstop_config.ini'))){throw 'Partial loader found. Repair BepInEx 5 x64 before continuing.'};" ^
  " if(!$loader -and (![IO.File]::Exists($core) -or ![IO.File]::Exists($g+'/BepInEx/core/BepInEx.Preloader.dll') -or ![IO.File]::Exists($g+'/doorstop_config.ini') -or [Reflection.AssemblyName]::GetAssemblyName($core).Version.Major -ne 5)){throw 'Existing loader detected. Check BepInEx 5 x64 and winhttp.dll. Setup will not overwrite another loader.'};" ^
  " Add-Type -AssemblyName System.IO.Compression.FileSystem; [void][IO.Directory]::CreateDirectory($tempDir); $add=@{};" ^
  " if($loader){$a=Archive 'https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip' '82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4';" ^
  " try{foreach($e in $a.Entries){if($e.FullName -match '^(BepInEx/core/[^/]+|winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$'){ $add[$e.FullName]=$e }}}catch{$a.Dispose();throw} };" ^
  " if($need){$nv=Archive 'https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip' '32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b';" ^
  " foreach($f in $deps.Keys){$add[$rt+'/'+$f]=$nv.GetEntry('bin/x64/'+$f)}};" ^
  " foreach($f in $add.Keys){$dst=$tempDir+'/'+$f; [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst)); [IO.Compression.ZipFileExtensions]::ExtractToFile($add[$f],$dst); $files[$f]=(Digest $dst)};" ^
  " if($need){foreach($f in $deps.Keys){if($files[$rt+'/'+$f] -ne $deps[$f]){throw ('Unexpected NVIDIA file '+$f)}}};" ^
  " $changed=@{}; try{foreach($f in $files.Keys){$dst=$g+'/'+$f; if(MatchesFile $dst $files[$f]){continue}; $from=if($add.ContainsKey($f)){$tempDir+'/'+$f}else{$src+$f};" ^
  " $parent=[IO.Path]::GetDirectoryName($dst); [void][IO.Directory]::CreateDirectory($parent); $tmp=$dst+'.'+[Guid]::NewGuid().ToString('N')+'.tmp';" ^
  " try{[IO.File]::Copy($from,$tmp); if(!(MatchesFile $tmp $files[$f])){throw ('Could not verify '+$f)};" ^
  " if([IO.File]::Exists($dst)){$bak=$tmp+'.old'; [IO.File]::Replace($tmp,$dst,$bak); $changed[$dst]=$bak}else{[IO.File]::Move($tmp,$dst); $changed[$dst]=$null}" ^
  " }finally{if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}}; if(!(MatchesFile $dst $files[$f])){throw ('Cannot verify '+$f)}}}" ^
  " catch{foreach($file in $changed.Keys){if($changed[$file]){[IO.File]::Copy($changed[$file],$file,$true)}else{[IO.File]::Delete($file)}}; throw};" ^
  " foreach($bak in $changed.Values){if($bak){[IO.File]::Delete($bak)}};" ^
  " Write-Host 'Installation verified. In Steam choose Properties > General > Selected Launch Option.' -ForegroundColor Green;" ^
  " if($dlss){Write-Host 'Select DirectX 12 for DLSS.'}else{Write-Host 'Select Vulkan for FSR. Restart once after reaching the menu.'}; Write-Host 'Open Settings > Graphics to enable frame generation.';" ^
  "}catch{Write-Host $_.Exception.Message -ForegroundColor Red;exit 1}finally{if($nv){$nv.Dispose()};if($a){$a.Dispose()};if([IO.Directory]::Exists($tempDir)){[IO.Directory]::Delete($tempDir,$true)}}"
set "result=%errorlevel%"
if defined interactive pause
exit /b %result%

#!/bin/sh
# Builds Sovereign.exe with the C# compiler that ships with Windows (.NET Framework 4.x)
cd "$(dirname "$0")"
export MSYS2_ARG_CONV_EXCL='*'
FW=/c/Windows/Microsoft.NET/Framework64/v4.0.30319
WPF='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
FWWIN='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
WINMD='C:\Windows\System32\WinMetadata'   # Windows' media controls (what's playing), for the Music page
OUT='..\Sovereign\Sovereign.exe'
[ -n "$1" ] && OUT="$1"   # optional: build somewhere else (e.g. while Sovereign is running)
ICON=""
[ -f app.ico ] && ICON="-win32icon:app.ico"
LOGO=""
VOICE=""
[ -f welcome.wav ] && VOICE="-resource:welcome.wav,welcome.wav"
for f in logo.png logo-small.png tile.png tile-small.png; do [ -f $f ] && LOGO="$LOGO -resource:$f,$f"; done
# ffmpeg.exe and ffprobe.exe go inside Sovereign.exe (made by bundle.ps1)
BUNDLE=""
[ -f bundle/stamp.txt ] && BUNDLE='-resource:bundle\stamp.txt,bundle.stamp -resource:bundle\ffmpeg.exe.gz,bundle.ffmpeg.exe.gz -resource:bundle\ffprobe.exe.gz,bundle.ffprobe.exe.gz'
# Equalizer APO's own files for the Mic sets page, a program of its own (see MicEngine.cs and "About these files.txt" in it)
[ -f languages.txt ] && LOGO="$LOGO -resource:languages.txt,languages.txt"
[ -f bundle/mic-engine.zip ] && BUNDLE="$BUNDLE "'-resource:bundle\mic-engine.zip,mic-engine.zip'
[ -f bundle/mice.zip ] && BUNDLE="$BUNDLE "'-resource:bundle\mice.zip,mice.zip'
"$FW/csc.exe" -nologo -target:winexe -platform:x64 -optimize+ -codepage:65001 $ICON \
  "-out:$OUT" -resource:Theme.xaml,Theme.xaml -resource:ApoTheme.xaml,ApoTheme.xaml -resource:Blur.hlsl,Blur.hlsl $LOGO $VOICE $BUNDLE \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Core.dll -r:Microsoft.VisualBasic.dll -r:System.Xaml.dll \
  "-r:$WPF\PresentationFramework.dll" "-r:$WPF\PresentationCore.dll" "-r:$WPF\WindowsBase.dll" "-r:$WPF\System.Speech.dll" \
  -r:System.ServiceProcess.dll -r:System.IO.Compression.dll -r:System.Web.Extensions.dll "-r:$FWWIN\System.Runtime.dll" \
  -r:System.Management.dll -r:System.Security.dll \
  "-r:$WINMD\Windows.Foundation.winmd" "-r:$WINMD\Windows.Media.winmd" "-r:$WINMD\Windows.Storage.winmd" \
  *.cs

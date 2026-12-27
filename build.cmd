@echo off
rem Builds everything of the public release into the folder dist: the mods and the launcher.
rem   build.cmd                              with the modded game in its usual folder
rem   build.cmd "D:\...\MelonLoader"         with the MelonLoader folder of another modded game
rem Only the launcher:
rem   build.cmd launcher [file.exe] [/define:TEST]
rem Needs the .NET SDK, and a modded game that was started once. The launcher uses the C# compiler that comes with Windows.
setlocal
set ROOT=%~dp0
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set ART=%ROOT%packages\maker\assets
set LOOK="/win32icon:%ART%\icon.ico" /resource:Window.xaml,Window.xaml
for %%f in (logo.png inter.ttf inter-bold.ttf mono.ttf mono-bold.ttf spartan.otf) do call set LOOK=%%LOOK%% "/resource:%ART%\%%f,%%f"
set CSC="%NET%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/lib:%NET%\WPF" /reference:PresentationFramework.dll /reference:PresentationCore.dll /reference:WindowsBase.dll /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll
if /i "%~1"=="launcher" goto launcher

set DIST=%ROOT%dist
set MELON=
if not "%~1"=="" set MELON="-p:MelonDir=%~1"
if not exist "%DIST%\Mods" mkdir "%DIST%\Mods"
for %%m in (PrivateServer\mod ModManager OfflineBypass CustomGhosts CustomCassettes PhasmophobiaQOL GhostHuntingSong SmootherMultiplayer MapMaker) do (
  echo Building %%m
  dotnet build "%ROOT%%%m" -c Release -nologo -v q -p:NoDeploy=true %MELON% || goto failed
  for %%d in (%%m) do if /i "%%~nd"=="mod" (copy /y "%ROOT%%%m\bin\Release\net6.0\PrivateServer.dll" "%DIST%\Mods" >nul || goto failed) else (copy /y "%ROOT%%%m\bin\Release\net6.0\%%~nd.dll" "%DIST%\Mods" >nul || goto failed)
)
echo Building the launcher
call "%~f0" launcher "%DIST%\Phasmophobia Modded.exe" || goto failed
echo Done: %DIST%
exit /b 0

:launcher
set OUT=%ROOT%PrivateServer\launcher\Phasmophobia Modded.exe
if not "%~2"=="" set OUT=%~f2
cd /d "%ROOT%PrivateServer\launcher"
%CSC% %~3 %LOOK% "/out:%OUT%" Launcher.cs LauncherWindow.cs Updates.cs ModFiles.cs Feed.cs Game.cs Look.cs ..\..\Shared\PackVersion.cs
exit /b %ERRORLEVEL%

:failed
echo Something could not be built. See the messages above.
exit /b 1

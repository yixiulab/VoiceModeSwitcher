@echo off
rem 一键声音模式构建脚本：在 Windows 上用系统自带 csc.exe 编译（零依赖）
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
%CSC% /nologo /platform:x64 /target:exe /win32icon:app.ico /out:VoiceModeSwitcher.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Management.dll src\Program.cs
if %ERRORLEVEL% NEQ 0 (
  echo 编译失败
  exit /b 1
)
echo 编译成功，跑自检：
VoiceModeSwitcher.exe --selftest

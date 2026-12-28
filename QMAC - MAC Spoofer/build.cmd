@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /reference:System.Management.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:QMAC.exe QMAC.cs

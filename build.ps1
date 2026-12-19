param([switch]$Test,[switch]$English)
$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot\src"
try {
 $fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
 $name='DastBede'
 $extra=@()
 $out='../release'
 $dir="."
 if($English){$dir="../src-en";$name="DastBede-EN"}
 if($Test){$name='Harness';$extra=@('/define:TEST',"$PSScriptRoot\tests\Harness.cs");$out='../tests'}
 $rw=New-Object System.Resources.ResourceWriter "$PSScriptRoot\src\$name.g.resources"
 $rw.AddResource('font.ttf',[IO.File]::OpenRead("$PSScriptRoot\src\font.ttf"),$true)
 $rw.Close()
 & "$fx\csc.exe" /nologo /target:winexe /win32icon:app.ico /res:logo.png,logo.png /optimize+ /codepage:65001 "/out:$out/$name.exe" "/lib:$fx\WPF" /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll,QRCoder.dll "/res:$name.g.resources" /res:QRCoder.dll,qr "/res:$dir/ui.xaml,ui" /res:font.ttf,font.ttf "/res:$dir/index.html,index.html" "/res:$dir/app.js,app.js" "$dir/Session.cs" "$dir/Desktop.cs" @extra
 if($LASTEXITCODE){throw "Build failed"}
} finally {Pop-Location}




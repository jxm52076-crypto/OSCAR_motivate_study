param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $argsList = @('/nologo','/utf8output','/optimize+','/codepage:65001',"/lib:$fx\WPF",'/reference:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll','/resource:Main.xaml,Main.xaml','/resource:assets\forest.png,forest.png','/resource:assets\rabbit.ico,rabbit.ico','/win32icon:assets\rabbit.ico')
    if ($Test) {
        & "$fx\csc.exe" @argsList /target:exe /main:Bamboo.Tests /out:tests\Test.exe App.cs Clock.cs Calendar.cs tests\Tests.cs
        if ($LASTEXITCODE) { throw "Test build failed" }
        & .\tests\Test.exe
        if ($LASTEXITCODE) { throw "Tests failed" }
    } else {
        & "$fx\csc.exe" @argsList /target:winexe /out:竹间自习.exe App.cs Clock.cs Calendar.cs
        if ($LASTEXITCODE) { throw "Build failed" }
    }
} finally { Pop-Location }

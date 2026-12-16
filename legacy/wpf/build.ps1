# Builds Dayline.exe with the C# compiler that ships with Windows. Nothing to install.
#   .\build.ps1               build the widget
#   .\build.ps1 -Out x.exe    build somewhere else, e.g. while Dayline.exe is running
#   .\build.ps1 -Test         build and run the calendar engine tests only
param([switch]$Test, [string]$Out = 'Dayline.exe')

$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$csc = "$fw\csc.exe"

# Project paths stay relative because csc splits /resource on commas, and a parent folder may contain one.
Push-Location $PSScriptRoot
try {
    if ($Test) {
        $exe = Join-Path $env:TEMP 'dayline-tests.exe'
        & $csc /nologo /optimize+ /target:exe "/out:$exe" `
            "/reference:$fw\System.Net.Http.dll" "/reference:$fw\System.Web.Extensions.dll" `
            src\Ics.cs src\DayPlan.cs src\Needs.cs src\Due.cs src\Planner.cs src\Habits.cs src\Review.cs src\Integrations.cs src\GoogleTasks.cs test\Tests.cs test\DueTests.cs
        $code = $LASTEXITCODE
        if ($code -eq 0) {
            & $exe
            $code = $LASTEXITCODE
            Remove-Item $exe -ErrorAction SilentlyContinue
        }
    }
    else {
        if (-not (Test-Path 'src\dayline.ico')) { & (Join-Path $PSScriptRoot 'src\make-icon.ps1') (Join-Path $PSScriptRoot 'src\dayline.ico') }

        $refs = @(
            "$wpf\PresentationCore.dll", "$wpf\PresentationFramework.dll", "$wpf\WindowsBase.dll",
            "$fw\System.Xaml.dll", "$fw\System.Net.Http.dll", "$fw\System.Security.dll",
            "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$wpf\UIAutomationProvider.dll",
            "$wpf\UIAutomationTypes.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Runtime.dll"
        ) + @('Foundation', 'Media', 'Graphics', 'Storage', 'Globalization' | ForEach-Object { "$env:WINDIR\System32\WinMetadata\Windows.$_.winmd" }) | ForEach-Object { "/reference:$_" }

        & $csc /nologo /optimize+ /target:winexe "/out:$Out" `
            /win32icon:src\dayline.ico /win32manifest:src\app.manifest `
            "/resource:src\Theme.xaml,Theme.xaml" "/resource:src\dayline.ico,Dayline.ico" `
            @refs src\*.cs
        $code = $LASTEXITCODE
    }
}
finally { Pop-Location }
exit $code

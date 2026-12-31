# Перший запуск готової програми, як у людини без Python і .NET: старт, кнопка «Завантажити модель», озвучення, закриття.
param([string]$Exe = "$PSScriptRoot\..\dist\Balakun.exe", [string]$Models)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]
function Find-By($root, $property, $value) { $root.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($property, $value))) }
function Push-Button($id) { (Find-By $window $A::AutomationIdProperty $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Wait-Until($what, $seconds, $test) {
    $end = (Get-Date).AddSeconds($seconds)
    while (-not (& $test)) {
        if ($app.HasExited) { throw "Програма закрилася сама: $what" }
        if ((Get-Date) -gt $end) { throw "Не дочекалися: $what" }
        Start-Sleep -Milliseconds 400
    }
    "OK  $what"
}
$dir = Join-Path ([IO.Path]::GetTempPath()) ("balakun-smoke-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $dir | Out-Null
if ($Models) { cmd /c mklink /J "$dir\models" (Resolve-Path $Models).Path | Out-Null }

# Нічого зі встановленого на комп'ютері програма знайти не повинна
$start = New-Object Diagnostics.ProcessStartInfo (Resolve-Path $Exe).Path
$start.UseShellExecute = $false
$start.EnvironmentVariables["PATH"] = "$env:SystemRoot\System32;$env:SystemRoot"
foreach ($name in @($start.EnvironmentVariables.Keys)) { if ($name -match "^(DOTNET|PYTHON|UV_)") { $start.EnvironmentVariables.Remove($name) } }
$start.EnvironmentVariables["BALAKUN_HOME"] = $dir
$app = [Diagnostics.Process]::Start($start)
try {
    Wait-Until "вікно з'явилося" 60 { $script:window = $A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $app.Id))); $window }
    if (-not $Models) {
        Wait-Until "є кнопка «Завантажити модель»" 20 { Find-By $window $A::AutomationIdProperty "DownloadButton" }
        Push-Button "DownloadButton"
    }
    Wait-Until "рушій готовий" 900 { $b = Find-By $window $A::AutomationIdProperty "MarkButton"; $b -and $b.Current.IsEnabled }
    (Find-By $window $A::AutomationIdProperty "Editor").GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue("Привіт! Це перший запуск.")
    Push-Button "SpeakButton"
    Wait-Until "текст озвучено" 90 { (Find-By $window $A::AutomationIdProperty "SaveButton").Current.IsEnabled }

    $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id)" | ForEach-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue })
    $engine = $children | Where-Object ProcessName -eq "python"
    if (-not $engine) { throw "Рушій не працює" }
    $modules = @($engine.Modules) + @($app.Modules)
    foreach ($m in $modules) {
        $system = $m.FileName -like "$env:SystemRoot\*"
        if ($m.ModuleName -match "^(msvcp|vcruntime)\d" -and $system -and $engine.Modules.FileName -contains $m.FileName) { throw "Рушій узяв бібліотеку з Windows, на чистій її не буде: $($m.FileName)" }
        if (-not $system -and $m.FileName -match "\\(dotnet|Python3\d+)\\") { throw "Програма взяла чуже: $($m.FileName)" }
    }
    "OK  усі бібліотеки свої"
    # Без колонок програма показує пояснення, його треба закрити
    $note = Find-By $window $A::NameProperty "Зрозуміло"
    if ($note) { $note.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
    $app.CloseMainWindow() | Out-Null
    if (-not $app.WaitForExit(15000)) { throw "Програма не закрилася" }
    if (-not $engine.WaitForExit(5000)) { throw "Рушій лишився працювати" }
    "OK  програма й рушій закрилися"
}
finally {
    if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit(5000) | Out-Null; Start-Sleep 1 }
    if ($Models) { cmd /c rmdir "$dir\models" }
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
}

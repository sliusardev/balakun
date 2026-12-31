# Збирає dist\Balakun.exe: рушій на Python + вікно на C# + .NET 10 в одному файлі.
# Потрібні .NET SDK 10 та uv (https://docs.astral.sh/uv/).
param([string]$Uv = "uv", [switch]$KeepVersion)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$build = Join-Path $root "build"
$pack = Join-Path $build "engine"
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
New-Item -ItemType Directory -Force $pack | Out-Null
function Assert-Exit { if ($LASTEXITCODE -ne 0) { throw "Крок завершився з кодом $LASTEXITCODE" } }

$env:UV_PYTHON_INSTALL_DIR = Join-Path $root ".work\python"
& $Uv python install 3.12; Assert-Exit
$python = (& $Uv python find --managed-python --no-project 3.12); Assert-Exit
Copy-Item (Split-Path $python) (Join-Path $pack "python") -Recurse
foreach ($p in "tcl", "include", "libs", "Scripts", "share", "Lib\test", "Lib\idlelib", "Lib\tkinter", "Lib\turtledemo", "Lib\ensurepip", "Lib\site-packages", "Lib\lib2to3", "Lib\pydoc_data", "DLLs\_tkinter.pyd", "DLLs\tcl86t.dll", "DLLs\tk86t.dll", "DLLs\sqlite3.dll", "DLLs\_sqlite3.pyd") {
    $f = Join-Path $pack "python\$p"
    if (Test-Path $f) { Remove-Item $f -Recurse -Force }
}
& $Uv pip install --python $python --target (Join-Path $pack "packages") --link-mode copy --only-binary ":all:" -r (Join-Path $root "engine\requirements.txt"); Assert-Exit
# onnxruntime потребує бібліотек Visual C++, яких у чистій Windows немає. Кладемо їх поруч із python.exe
$msvc = Join-Path $build "msvc"
& $Uv pip install --python $python --target $msvc --link-mode copy --only-binary ":all:" msvc-runtime; Assert-Exit
foreach ($f in "msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll") {
    $dll = Get-ChildItem $msvc -Recurse -Filter $f | Select-Object -First 1
    if (-not $dll) { throw "Немає $f" }
    Copy-Item $dll.FullName (Join-Path $pack "python") -Force
}
foreach ($d in "balakun", "vendor", "run.py") { Copy-Item (Join-Path $root "engine\$d") $pack -Recurse }
Get-ChildItem $pack -Recurse -Directory | Where-Object { $_.Name -in "__pycache__", "tests" } | Sort-Object FullName -Descending | Remove-Item -Recurse -Force
Get-ChildItem $pack -Recurse -File -Include *.pdb, *.pyi, *.lib, *.h | Remove-Item -Force

& (Join-Path $pack "python\python.exe") -I -X utf8 (Join-Path $PSScriptRoot "zip_engine.py") $pack (Join-Path $build "engine.zip"); Assert-Exit
# Кожна збірка має власний номер, його видно в «Налаштуваннях». Реліз на GitHub лишає той, що в коді (-KeepVersion)
if (-not $KeepVersion) {
    $project = Join-Path $root "app\Balakun.csproj"
    $xml = [IO.File]::ReadAllText($project)
    $v = [version][regex]::Match($xml, "<Version>(.+?)</Version>").Groups[1].Value
    [IO.File]::WriteAllText($project, $xml.Replace("<Version>$v</Version>", "<Version>$($v.Major).$($v.Minor).$($v.Build + 1)</Version>"))
}
dotnet publish (Join-Path $root "app\Balakun.csproj") -c Release -o (Join-Path $root "dist") --nologo -v q; Assert-Exit
Get-Item (Join-Path $root "dist\Balakun.exe") | Select-Object FullName, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB) } }

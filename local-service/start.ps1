param(
    [string]$BindAddress = "127.0.0.1",
    [int]$Port = 8765,
    [string]$Model = "small",
    [string]$Device = "cpu",
    [string]$ComputeType = "int8",
    [switch]$DownloadModel,
    [switch]$DownloadVoice
)
$ErrorActionPreference = "Stop"
$serviceRoot = $PSScriptRoot
$envPath = Join-Path $serviceRoot ".env"
$allowed = @("DEEPSEEK_API_KEY", "DEEPSEEK_MODEL", "PIPER_MODEL", "PACHES_SERVICE_TOKEN")
if (Test-Path -LiteralPath $envPath) {
    foreach ($line in Get-Content -LiteralPath $envPath -Encoding UTF8) {
        if ($line -match '^\s*([A-Z_]+)\s*=(.*)$' -and $allowed -contains $Matches[1]) {
            $name = $Matches[1]
            $value = $Matches[2].Trim().Trim('"').Trim("'")
            [Environment]::SetEnvironmentVariable($name, $value, "Process")
        }
    }
}
$pythonPath = Join-Path $serviceRoot ".venv/python.exe"
if (!(Test-Path -LiteralPath $pythonPath)) {
    $pythonPath = Join-Path $serviceRoot ".venv/Scripts/python.exe"
}
if (!(Test-Path -LiteralPath $pythonPath)) {
    throw "Create a Python 3.10+ environment in local-service/.venv and install requirements.txt first. See README.md."
}
if ($DownloadVoice) {
    $voiceDirectory = Join-Path $serviceRoot "models/piper"
    & $pythonPath -m piper.download_voices --data-dir $voiceDirectory zh_CN-huayan-medium
    exit $LASTEXITCODE
}
$serviceArguments = @((Join-Path $serviceRoot "server.py"), "--host", $BindAddress, "--port", $Port, "--model", $Model, "--device", $Device, "--compute-type", $ComputeType)
if ($DownloadModel) { $serviceArguments += "--download-model" }
else { $serviceArguments += "--warmup" }
& $pythonPath @serviceArguments
exit $LASTEXITCODE

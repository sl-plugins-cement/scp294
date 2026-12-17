# Run in Windows PowerShell 5.1 after a Release build. Uses the server's actual LabAPI YAML codec.
# -OutFile regenerates the shipped config.yml template from OperationalConfig. -Dll tests another build output.
param([string]$OutFile, [string]$Managed, [string]$Dll)
$ErrorActionPreference = 'Stop'
if (!$Managed) {
    $root = if ($env:SCPSL_METAREPO) { $env:SCPSL_METAREPO } else { (Resolve-Path "$PSScriptRoot/../../../..").Path }
    $Managed = Join-Path $root '.deps/scpsl/Managed'
}
foreach ($name in 'YamlDotNet','LabApi','Assembly-CSharp','UnityEngine.CoreModule','Mirror') {
    $null = [Reflection.Assembly]::LoadFrom("$Managed/$name.dll")
}
if (!$Dll) { $Dll = "$PSScriptRoot/../bin/Release/net48/SCP294.dll" }
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path $Dll))
$schema = $asm.GetType('Qlz.OperationalConfig', $true)
$runtime = $asm.GetType('Qlz.Config', $true)
$writer = [LabApi.Loader.Features.Yaml.YamlConfigParser]::Serializer
$reader = [LabApi.Loader.Features.Yaml.YamlConfigParser]::Deserializer
$template = $writer.Serialize([Activator]::CreateInstance($schema)).Replace("`r`n","`n")
# LabAPI leaves a space after the colon for blank values. Keep the checked-in file free of trailing spaces.
$template = $template -replace '(?m) +$', ''
function Resolve-Overrides([string]$Yaml) { $schema::ResolveOrDefault($reader.Deserialize($Yaml, $schema)) }
function Show($config) { $writer.Serialize($config) }

$default = [Activator]::CreateInstance($runtime)
$full = Show $default
# Every blank or empty document keeps the build's values.
foreach ($yaml in '', '   ', '# no overrides', '{}', $template) {
    if ((Show (Resolve-Overrides $yaml)) -cne $full) { throw 'Defaults changed on load' }
}

# The template lists exactly the operational keys and none of the balance keys.
$expected = 'is_enabled','machine_position','machine_rotation','machine_scale','machine_music_radius','machine_music_volume',
    'personal_cooldown','blocked_reinforcement_forces','spawn_on_round_start','spawn_delay','spawn_broadcast_duration',
    'jiahao_music_path','jiahao_music_radius','jiahao_music_volume','hint_message_duration','item_hint_y'
$keys = [regex]::Matches($template, '(?m)^([a-z_0-9]+):') | ForEach-Object { $_.Groups[1].Value }
if (($keys -join ',') -cne ($expected -join ',')) { throw "Template keys differ: $($keys -join ', ')" }
if ($template -cmatch '(?m)^[a-z_0-9]+: *\S') { throw 'Template assigns a value' }

# An existing full config from before this change still loads, resolves to the same operational values and
# ignores the keys that moved into code.
$legacy = [IO.File]::ReadAllText("$PSScriptRoot/legacy-config.yml")
if ((Show (Resolve-Overrides $legacy)) -cne $full) { throw 'A legacy config resolved to different operational values' }
$legacyKeys = [regex]::Matches($legacy, '(?m)^([a-z_0-9]+):') | ForEach-Object { $_.Groups[1].Value }
if (($legacyKeys | Where-Object { $expected -cnotcontains $_ }).Count -ne 33) { throw 'Legacy fixture should carry 33 removed keys' }

# Sparse and explicit overrides, including values equal to a default.
$partial = Resolve-Overrides @'
is_enabled: false
machine_scale: 5
spawn_delay: 0
machine_position: {x: 1, y: 2, z: 3}
blocked_reinforcement_forces: {}
jiahao_music_path:
ahead_chance_percent: 50
'@
if ($partial.IsEnabled -or $partial.MachineScale -ne 5 -or $partial.SpawnDelay -ne 0 -or $partial.MachinePosition.y -ne 2 -or
    $partial.BlockedReinforcementForces.Count -ne 0 -or $partial.JiahaoMusicPath -ne $default.JiahaoMusicPath -or
    $partial.MachineRotation.y -ne $default.MachineRotation.y) { throw 'Unexpected sparse override result' }
if ((Resolve-Overrides 'blocked_reinforcement_forces:').BlockedReinforcementForces.Count -ne $default.BlockedReinforcementForces.Count) {
    throw 'A blank force map must keep the default'
}

$bytes = [Text.Encoding]::UTF8.GetBytes($template)
if (!$OutFile -and [IO.File]::ReadAllText("$PSScriptRoot/../config.yml").Replace("`r`n","`n") -cne $template) {
    throw 'config.yml differs from the LabAPI schema. Regenerate with -OutFile config.yml.'
}
if ($OutFile) { [IO.File]::WriteAllBytes($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile), $bytes) }
Write-Host "PASS operational YAML ($($bytes.Length) bytes), defaults, legacy full-file compatibility and sparse overrides"

# Run from any directory: powershell -NoProfile -File scripts/Test-GyroVelocity.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

function Assert-True($condition, [string]$message) {
	if (-not $condition) { throw $message }
}

$motion = Get-Content (Join-Path $root 'HandheldCompanion/Managers/MotionManager.cs') -Raw
$process = $motion.Substring($motion.IndexOf('private static void ProcessMotion'))
Assert-True ($process -match 'if \(motionInput != MotionInput\.JoystickSteering\)\s+output \*= gyroAction\.VelocityScale;') 'Always apply the linear rate gain, excluding steering.'
Assert-True ($process -notmatch '\bdelta\b') 'Motion processing must not integrate elapsed time before the output consumer.'
Assert-True ($motion -notmatch 'accumulatedDisplacement|ConsumeVelocityOutput|private static GyroActions') 'Motion processing must not retain a shared action or displacement queue.'
Assert-True ($process -match 'GyroActions\? gyroAction = action as GyroActions;') 'Resolve the current gyro action per report.'
Assert-True ($process -match 'currentLayout\?\.GyroLayout\.TryGetValue') 'A missing layout must be treated as unmapped.'
Assert-True ($process -match 'bool MotionMapped = gyroAction is not null && gyroAction\.actionType != ActionType\.Disabled;') 'Missing actions must not be considered mapped.'
Assert-True ($process -match 'if \(gyroAction is null \|\| !MotionTriggered \|\| !MotionMapped\)\s+return;') 'Unmapped, disabled, and inactive motion must not produce output.'
foreach ($axis in 'GyroX', 'GyroY') {
	$clear = $process.IndexOf("controllerState.AxisState[AxisFlags.$axis] = 0;")
	Assert-True ($clear -ge 0 -and $clear -lt $process.IndexOf('return;')) "Clear $axis before any early return."
}

# Source guards tie the numerical model below to the production routing and formulas.
$savedRate = $process.IndexOf('controllerState.GyroState.MappedOutput = output;')
Assert-True ($savedRate -ge 0 -and $savedRate -lt $process.IndexOf('short outputX =')) 'Save floating-point mouse rates before clipping virtual stick axes.'
Assert-True ($process.IndexOf('controllerState.GyroState.MappedOutput = Vector2.Zero;') -lt $process.IndexOf('return;') -and $process.Contains('controllerState.GyroState.MappedOutput = Vector2.Zero;')) 'Clear float output before any unmapped/inactive return.'
$layout = Get-Content (Join-Path $root 'HandheldCompanion/Managers/LayoutManager.cs') -Raw
Assert-True ($layout -match 'if \(mA.UsesGyroVelocity\)\s+layout.vector = state.GyroState.MappedOutput;') 'Gyro mouse actions must receive unclipped rates.'
$state = Get-Content (Join-Path $root 'HandheldCompanion/Inputs/GyroState.cs') -Raw
Assert-True ($state -match 'internal Vector2 MappedOutput;') 'Keep the mapped rate floating-point and runtime-only.'
Assert-True ($state -match 'MappedOutput = Vector2.Zero;') 'Neutralizing motion must clear the mapped rate.'
Assert-True ($state -match 'MappedOutput = src.MappedOutput;') 'Motion copies/clones must retain the mapped rate.'
$mouse = Get-Content (Join-Path $root 'HandheldCompanion/Actions/MouseActions.cs') -Raw
Assert-True ($mouse -match 'ExpectedTicksPerSecond = 125f;') 'Mouse timing baseline changed.'
Assert-True ($mouse -match 'internal bool UsesGyroVelocity => MotionInput != MotionInput.JoystickSteering &&\s+MouseType is MouseActionsType.Move or MouseActionsType.Scroll;') 'All gyro relative mouse/scroll must use the float path; exclude steering.'
Assert-True ($mouse -match 'bool isGyroVelocity = layout.flags == AxisLayoutFlags.Gyroscope && UsesGyroVelocity;') 'Do not change physical stick or pad processing.'
$gyroBranch = [regex]::Match($mouse, '(?s)if \(isGyroVelocity\)\s*\{(.*?)\}\s*else switch').Groups[1].Value
Assert-True ($gyroBranch -match 'deltaVector = outVector / short.MaxValue;') 'Normalize float rates without clipping or stick deadzones.'
Assert-True ($gyroBranch -notmatch 'ComputeStickDelta|Math.Clamp') 'Fast gyro movement must not saturate at the stick range.'
Assert-True ($mouse -match 'if \(Filtering && !isGyroVelocity\)') 'Pad smoothing must not delay gyro flicks.'
Assert-True ($mouse -match 'ApplyAcceleration\(deltaVector, delta, isGyroVelocity\);\s+if \(isGyroVelocity\)\s+deltaVector \*= delta / 1000f \* ExpectedTicksPerSecond;') 'Evaluate acceleration from rates, then integrate time once.'
Assert-True ($mouse -match '(?s)if \(!isGyroVelocity\)\s*\{.*?mag = accelMemory;\s*\}') 'Gyro acceleration must use instantaneous speed, not smoothed history.'
Assert-True ($mouse -match 'sensitivityScale = MouseType == MouseActionsType.Move \? 0.3f : 0.1f;') 'Mouse/scroll gain changed.'
Assert-True ($mouse -match 'deltaVector \+= remainder;') 'Retain fractional mouse movement.'

# Each speed covers the same angle. Two exceed the old short clamp; partial final samples preserve the angle.
foreach ($gain in 0.1, 1.0, 2.5, 5.0) {
	foreach ($sign in -1, 1) {
		foreach ($acceleration in 1.0, 2.0) {
			foreach ($outputScale in 0.3, 0.1) {
				$previousTravel = 0.0
				foreach ($rate in 6000.0, 60000.0, 600000.0) {
					$totals = @()
					foreach ($hz in 125, 250, 500, 1000) {
						foreach ($jitter in $false, $true) {
							$remaining = 3000.0 / $rate
							$norm = $sign * $rate * $gain / [int16]::MaxValue
							$t = [math]::Min(1.0, [math]::Abs($norm))
							$t = $t * $t * (3.0 - 2.0 * $t)
							$speed = $norm * (1.0 + 2.6 * ($acceleration - 1.0) * $t)
							$remainder = 0.0
							$pixels = 0.0
							$i = 0
							while ($remaining -gt 1e-12) {
								$interval = 1.0 / $hz
								if ($jitter) { $interval *= 0.5 + ($i % 2) }
								$seconds = [math]::Min($interval, $remaining)
								$step = $speed * $seconds * 125.0 * 35.0 * $outputScale + $remainder
								$whole = [math]::Truncate($step)
								$remainder = $step - $whole
								$pixels += $whole
								$remaining -= $seconds
								$i++
							}
							if ($acceleration -eq 1.0) {
								$expected = $sign * 3000.0 * $gain / [int16]::MaxValue * 125.0 * 35.0 * $outputScale
								Assert-True ([math]::Abs($pixels - $expected) -lt 1.001) 'Equal-angle fast/slow turns must give equal travel without acceleration, even above short range.'
							}
							$totals += [math]::Abs($pixels)
						}
					}
					$range = $totals | Measure-Object -Minimum -Maximum
					Assert-True (($range.Maximum - $range.Minimum) -le 1) 'Travel must be polling-rate/jitter independent within one rounding unit.'
					Assert-True ($range.Minimum + 1 -ge $previousTravel) 'Faster turns must not travel less, with or without acceleration.'
					$previousTravel = $range.Minimum
				}
			}
		}
	}
}

$profiles = Get-Content (Join-Path $root 'HandheldCompanion/ViewModels/Pages/ProfilesPageViewModel.cs') -Raw
$outputMode = [regex]::Match($profiles, '(?s)public int OutputMode\b.*?private int _InputMode').Value
Assert-True ($outputMode -match 'preservedVelocityScale = existingGyroAction.VelocityScale;') 'Snapshot the previous Velocity scale.'
$editor = Get-Content (Join-Path $root 'HandheldCompanion/ViewModels/Layout/Mappings/GyroMappingViewModel.cs') -Raw
$model = Get-Content (Join-Path $root 'HandheldCompanion/Actions/GyroActions.cs') -Raw
$templates = Get-Content (Join-Path $root 'HandheldCompanion/Views/TemplatesDictionary.xaml') -Raw
foreach ($source in $motion, $layout, $mouse, $profiles, $editor, $model, $templates) {
	Assert-True ($source -notmatch 'GyroVelocityMode|VelocityMode|Velocity mode') 'Remove the obsolete mode enum, setting, bindings, and UI.'
}
Assert-True ($model -match 'public float VelocityScale = DefaultVelocityScale;') 'Retain the scale field and its serialized name.'
Assert-True ($model -match 'DefaultVelocityScale = 1.0f;') 'New mappings must default to unit scale.'
$scaleCard = ([xml]$templates).SelectSingleNode('//*[@Header="Velocity scale"]')
Assert-True ($null -ne $scaleCard -and -not $scaleCard.HasAttribute('Visibility')) 'The scale control must not depend on a removed mode.'
$actionTypes = [regex]::Match($editor, '(?s)protected override void ActionTypeChanged\b.*?protected override void TargetTypeChanged').Value
foreach ($entry in @(@($outputMode, 4), @($actionTypes, 3))) {
	$initializers = [regex]::Matches($entry[0], '(?s)new (?:AxisActions|MouseActions|TouchpadActions)\b[^\{]*\{(.*?)\};')
	Assert-True ($initializers.Count -eq $entry[1]) 'Unexpected output replacement paths; revisit coverage.'
	foreach ($initializer in $initializers) {
		Assert-True ($initializer.Value -match 'VelocityScale = (?:preservedVelocityScale|previousGyroAction\?\.VelocityScale \?\? GyroActions.DefaultVelocityScale)') 'Replacement must preserve VelocityScale.'
	}
}

Write-Output 'PASS: unconditional unclipped gyro handling, equal-angle fast/slow travel, polling rates/jitter, acceleration, motion reset/copy, removed mode setting/UI, and scale preservation.'

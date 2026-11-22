# Run from the repository root: powershell.exe -NoProfile -File checks/Check-AtlasProtocols.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) ('AtlasProtocols-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
	Copy-Item (Join-Path $root 'HandheldCompanion/Devices/Acer/Atlas8.Protocol.cs') $work
	Copy-Item (Join-Path $root 'HandheldCompanion/Devices/Acer/Atlas7.Protocol.cs') $work
	[IO.File]::WriteAllText((Join-Path $work 'Check.csproj'), '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
	[IO.File]::WriteAllText((Join-Path $work 'Program.cs'), @'
using System;
using System.Buffers.Binary;
using System.Linq;
using HandheldCompanion.Devices.Acer;
namespace HandheldCompanion.Devices.Acer { public partial class Atlas7 : Atlas8 { } }
class Check
{
	static void Require(bool condition, string name)
	{
		if (!condition) throw new Exception(name);
	}
	static ushort ExpectedButton(ushort code)
	{
		return code switch
		{
			1 => 0x1000, 2 => 0x2000, 3 => 0x4000, 4 => 0x8000,
			5 => 0x0100, 6 => 0x0200, 7 => 0x0020, 8 => 0x0010,
			9 => 0x0040, 10 => 0x0080, 0x90 => 1, 0x91 => 2, 0x92 => 4, 0x93 => 8, _ => 0
		};
	}
	static void Main()
	{
		byte[] report = new byte[15];
		report[0] = 0x9A;
		report[1] = 6;
		for (int code = 0; code <= ushort.MaxValue; code++)
		{
			ushort first = (ushort)code;
			ushort second = (ushort)(ushort.MaxValue - code);
			BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(3, 2), first);
			BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(5, 2), second);
			ushort expected = (ushort)(ExpectedButton(first) | ExpectedButton(second));
			Require(Atlas8.DecodeCombinationButtons(report) == expected, "Button mapping");
			Atlas8.DecodeCombinationFront(report, out bool guide, out bool qam);
			Require(guide == (first == 0xA1 || second == 0xA1), "Guide mapping");
			Require(qam == (first == 0xA0 || second == 0xA0), "QAM mapping");
		}
		var random = new Random(7);
		for (int sample = 0; sample < 10000; sample++)
		{
			random.NextBytes(report);
			report[0] = 0x9B;
			report[1] = 6;
			Require(Atlas8.TryDecodeCombinationAnalog(report, out var analog), "Analog accepted");
			ushort[] raw = new ushort[6];
			for (int index = 0; index < raw.Length; index++)
				raw[index] = BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(3 + index * 2, 2));
			Require(analog.LeftX == (short)(raw[0] - 32768) && analog.LeftY == (short)(32767 - raw[1]), "Left stick");
			Require(analog.RightX == (short)(raw[2] - 32768) && analog.RightY == (short)(32767 - raw[3]), "Right stick");
			int leftTrigger = (Math.Min(raw[4], (ushort)1023) * 255 + 511) / 1023;
			int rightTrigger = (Math.Min(raw[5], (ushort)1023) * 255 + 511) / 1023;
			Require(analog.LeftTrigger == leftTrigger && analog.RightTrigger == rightTrigger, "Triggers");
		}
		report[1] = 0;
		Require(!Atlas8.TryDecodeCombinationAnalog(report, out _), "Release ignored");
		Require(Atlas8.DecodeCombinationButtons(Array.Empty<byte>()) == 0, "Invalid length");
		Require(Atlas8.ModePacket()[4] == 0x26 && Atlas8.ModePacket(1)[4] == 0x24, "Mode packet");
		byte[] lighting = new byte[Atlas8.LightingLength];
		lighting[1] = 1;
		lighting[2] = 9;
		for (byte effect = 1; effect <= 2; effect++)
		{
			for (int speed = 0; speed <= 100; speed++)
			{
				byte[] edited = Atlas8.EditLighting(lighting, 67, effect, speed, 1, 2, 3, 4, 5, 6);
				Require(edited[3] == 20 - speed / 5 && edited[4] == 67, "Lighting fields");
				for (int slot = 0; slot < 8; slot++)
				{
					int colorOffset = 5 + slot * 3;
					byte[] color = slot >= 4 ? new byte[] { 1, 2, 3 } : new byte[] { 4, 5, 6 };
					Require(edited.AsSpan(colorOffset, 3).SequenceEqual(color), "LED side mapping");
				}
				if (effect == 2) Require(edited.AsSpan(32, 24).ToArray().All(value => value == 0), "Black keyframe");
				for (int maximumSpeed = 1; maximumSpeed <= 255; maximumSpeed++)
				{
					byte mode = 2;
					byte mask = 1;
					int ringSpeed = 0;
					if (effect == 2)
					{
						mode = 4;
						mask = 0;
						ringSpeed = ((20 - edited[3]) * maximumSpeed + 10) / 20;
					}
					byte[] expected = { 0xA4, 0x45, mode, 67, (byte)ringSpeed, 0, 4, 5, 6, mask, 0 };
					Require(Atlas7.RingPacket(edited, maximumSpeed).SequenceEqual(expected), "Ring packet");
				}
			}
		}
		var profiles = new (byte Mode, int Sustained, int Boost)[] { (0, 35, 65), (1, 30, 65), (2, 25, 45) };
		Require(Atlas7.SelectStockMode(20, 40, profiles) == 2, "Lowest stock ceiling");
		Require(Atlas7.SelectStockMode(20, 60, profiles) == 1, "Both stock limits required");
		Require(Atlas7.SelectStockMode(40, 65, profiles) == null, "Manual fallback");
		Console.WriteLine("Atlas protocol checks passed: button/front mappings, analog conversions, release guards, lighting, ring packets and stock selection.");
	}
}
'@)
	& dotnet run --project (Join-Path $work 'Check.csproj') --verbosity quiet
	if ($LASTEXITCODE -ne 0) { throw 'Atlas protocol checks failed.' }
}
finally {
	Remove-Item $work -Recurse -Force
}

// See LICENSE.txt for license information.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VictorBush.Ego.NefsEdit.Utility;

/// <summary>
/// Builds a redistributable mod package (patch.json, NefsModPatcher.exe, and optional external loose files).
/// </summary>
internal static class ModPackageExporter
{
	private static readonly Regex ProductNameRegex = new(
		@"(<configset\s+name\s*=\s*""Product""[^>]*>.*?<property\s+name\s*=\s*""Name""\s+value\s*=\s*"")([^""]+)("")",
		RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
	};

	internal sealed record LooseFileEntry(string SourceRelative, string TargetRelative, string Sha256);

	internal static string? TryReadProductName(byte[] configSkuBytes)
	{
		var text = Encoding.UTF8.GetString(configSkuBytes);
		var m = ProductNameRegex.Match(text);
		return m.Success ? m.Groups[2].Value : null;
	}

	internal static byte[] PatchConfigSkuBytes(byte[] configSkuBytes, string currentSku, string targetSku)
	{
		if (string.IsNullOrEmpty(currentSku))
		{
			throw new InvalidDataException("Current SKU folder name cannot be empty.");
		}

		if (string.IsNullOrEmpty(targetSku) || targetSku.Length != currentSku.Length)
		{
			throw new InvalidDataException(
				$"Target SKU '{targetSku}' must be the exact same length ({currentSku.Length} chars) as '{currentSku}'.");
		}

		var srcBytes = Encoding.ASCII.GetBytes(currentSku);
		var dstBytes = Encoding.ASCII.GetBytes(targetSku);
		if (srcBytes.Length != currentSku.Length || dstBytes.Length != targetSku.Length)
		{
			throw new InvalidDataException("SKU folder name must contain ASCII characters only.");
		}

		if (string.Equals(currentSku, targetSku, StringComparison.Ordinal))
		{
			return (byte[])configSkuBytes.Clone();
		}

		// Prefer replacing the exact Product.Name attribute in XML so other fields aren't touched
		var text = Encoding.UTF8.GetString(configSkuBytes);
		var match = ProductNameRegex.Match(text);
		if (match.Success && string.Equals(match.Groups[2].Value, currentSku, StringComparison.Ordinal))
		{
			var valGroup = match.Groups[2];
			var prefixByteLen = Encoding.UTF8.GetByteCount(text.AsSpan(0, valGroup.Index));
			if (prefixByteLen + srcBytes.Length <= configSkuBytes.Length &&
				configSkuBytes.AsSpan(prefixByteLen, srcBytes.Length).SequenceEqual(srcBytes))
			{
				var patchedXml = (byte[])configSkuBytes.Clone();
				dstBytes.CopyTo(patchedXml, prefixByteLen);
				return patchedXml;
			}
		}

		var patched = (byte[])configSkuBytes.Clone();
		var count = 0;
		for (var i = 0; i <= patched.Length - srcBytes.Length; i++)
		{
			if (patched.AsSpan(i, srcBytes.Length).SequenceEqual(srcBytes))
			{
				dstBytes.CopyTo(patched, i);
				count++;
				i += srcBytes.Length - 1;
			}
		}

		if (count == 0)
		{
			throw new InvalidDataException($"Could not find '{currentSku}' inside system/config_sku.xml.");
		}

		return patched;
	}

	internal static string BuildDefaultTargetSku(string sourceSku)
	{
		if (string.Equals(sourceSku, "2025_release", StringComparison.OrdinalIgnoreCase))
		{
			return "2025_russian";
		}

		if (string.Equals(sourceSku, "2025_russian", StringComparison.OrdinalIgnoreCase))
		{
			return "2025_russian";
		}

		if (sourceSku.Length >= 4)
		{
			return (sourceSku[..^4] + "_mod").PadRight(sourceSku.Length, '1')[..sourceSku.Length];
		}

		return new string('m', sourceSku.Length);
	}

	internal static string FormatModPackageJson(
		string packageName,
		string originalSha256,
		string patchedSha256,
		IReadOnlyList<HeadlessPatchUtility.PatchBlock> blocks,
		IReadOnlyList<LooseFileEntry> looseFiles)
	{
		var payload = new
		{
			package_name = packageName,
			dat_original = originalSha256,
			dat_installed = patchedSha256,
			patches = blocks.Select(b => new
			{
				offset = b.Offset,
				before = b.BeforeHex,
				after = b.AfterHex,
			}),
			relative_patches = blocks.Select(b => new
			{
				entry = b.EntryPath,
				relative_offset = b.RelativeOffset,
				before = b.BeforeHex,
				after = b.AfterHex,
			}),
			loose_files = looseFiles.Select(f => new
			{
				source = f.SourceRelative.Replace('\\', '/'),
				target = f.TargetRelative.Replace('\\', '/'),
				sha256 = f.Sha256,
			}),
		};

		return JsonSerializer.Serialize(payload, JsonOptions);
	}

	internal static string ComputeSha256File(string path)
	{
		using var fs = File.OpenRead(path);
		using var sha = SHA256.Create();
		return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
	}

	internal static void WritePatcherExecutable(string destExePath)
	{
		var prebuilt = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NefsModPatcher.exe");
		if (File.Exists(prebuilt))
		{
			File.Copy(prebuilt, destExePath, true);
			return;
		}

		var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
		if (!File.Exists(csc))
		{
			throw new FileNotFoundException("Neither prebuilt NefsModPatcher.exe nor .NET Framework csc.exe was found.");
		}

		var asm = Assembly.GetExecutingAssembly();
		var resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("NefsModPatcher.cs", StringComparison.OrdinalIgnoreCase))
			?? throw new InvalidOperationException("Embedded NefsModPatcher.cs resource missing.");

		var tempCs = Path.Combine(Path.GetTempPath(), $"NefsModPatcher-{Guid.NewGuid():N}.cs");
		try
		{
			using (var rs = asm.GetManifestResourceStream(resName)!)
			using (var fs = File.Create(tempCs))
			{
				rs.CopyTo(fs);
			}

			var psi = new ProcessStartInfo
			{
				FileName = csc,
				Arguments = $"/nologo /utf8output /target:winexe /platform:x64 /optimize+ /warn:4 /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /out:\"{destExePath}\" \"{tempCs}\"",
				CreateNoWindow = true,
				UseShellExecute = false,
				RedirectStandardError = true,
				RedirectStandardOutput = true,
			};

			using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start csc.exe.");
			var stdout = proc.StandardOutput.ReadToEnd();
			var stderr = proc.StandardError.ReadToEnd();
			proc.WaitForExit();
			if (proc.ExitCode != 0)
			{
				throw new InvalidOperationException($"Patcher compilation failed: {stdout}\n{stderr}");
			}
		}
		finally
		{
			if (File.Exists(tempCs))
			{
				File.Delete(tempCs);
			}
		}
	}
}

// See LICENSE.txt for license information.

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace VictorBush.Ego.NefsEdit.Utility;

/// <summary>
/// Builds 16-byte aligned patch descriptors between an original data file and in-place replacements.
/// </summary>
internal static class HeadlessPatchUtility
{
	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
	};

	internal sealed record ReplacementRegion(
		string EntryPath,
		long EntryOffset,
		byte[] NewBytes);

	internal sealed record PatchBlock(
		long Offset,
		long RelativeOffset,
		string EntryPath,
		string BeforeHex,
		string AfterHex);

	internal static List<PatchBlock> Compute16ByteDiffBlocks(
		Stream originalStream,
		IReadOnlyList<ReplacementRegion> regions)
	{
		var blocks = new List<PatchBlock>();
		var seenOffsets = new HashSet<long>();

		foreach (var region in regions.OrderBy(r => r.EntryOffset))
		{
			if (region.NewBytes.Length == 0)
			{
				continue;
			}

			var startAbs = region.EntryOffset;
			var endAbs = region.EntryOffset + region.NewBytes.Length;
			var alignedStart = startAbs & ~15L;
			var alignedEnd = (endAbs + 15L) & ~15L;

			if (alignedEnd > originalStream.Length)
			{
				throw new InvalidDataException($"Replacement region for '{region.EntryPath}' exceeds file length.");
			}

			var spanLen = checked((int)(alignedEnd - alignedStart));
			var origSlice = new byte[spanLen];
			originalStream.Seek(alignedStart, SeekOrigin.Begin);
			originalStream.ReadExactly(origSlice);

			var modSlice = (byte[])origSlice.Clone();
			var innerOffset = checked((int)(startAbs - alignedStart));
			Buffer.BlockCopy(region.NewBytes, 0, modSlice, innerOffset, region.NewBytes.Length);

			for (var pos = 0; pos < spanLen; pos += 16)
			{
				var absBlockOffset = alignedStart + pos;
				if (!seenOffsets.Add(absBlockOffset))
				{
					continue;
				}

				var origBlock = origSlice.AsSpan(pos, 16);
				var modBlock = modSlice.AsSpan(pos, 16);
				if (!origBlock.SequenceEqual(modBlock))
				{
					blocks.Add(new PatchBlock(
						absBlockOffset,
						absBlockOffset - region.EntryOffset,
						region.EntryPath.Replace('\\', '/'),
						Convert.ToHexString(origBlock).ToLowerInvariant(),
						Convert.ToHexString(modBlock).ToLowerInvariant()));
				}
			}
		}

		blocks.Sort((a, b) => a.Offset.CompareTo(b.Offset));
		return blocks;
	}

	internal static string ComputeSha256(Stream stream)
	{
		stream.Seek(0, SeekOrigin.Begin);
		using var sha = SHA256.Create();
		return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
	}

	internal static string FormatPatchJson(
		string originalSha256,
		string patchedSha256,
		IReadOnlyList<PatchBlock> blocks)
	{
		var payload = new
		{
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
		};

		return JsonSerializer.Serialize(payload, JsonOptions);
	}
}

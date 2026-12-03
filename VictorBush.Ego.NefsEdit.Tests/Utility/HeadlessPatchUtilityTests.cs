// See LICENSE.txt for license information.

using System.IO;
using VictorBush.Ego.NefsEdit.Utility;
using Xunit;

namespace VictorBush.Ego.NefsEdit.Tests.Utility;

public class HeadlessPatchUtilityTests
{
	[Fact]
	public void Compute16ByteDiffBlocks_DetectsChangedBlocksWithRelativeOffsets()
	{
		var original = new byte[128];
		for (var i = 0; i < original.Length; i++)
		{
			original[i] = (byte)i;
		}

		// Entry starts at offset 32 (0x20), length 48; modify bytes at relative offset 4 and 20
		var replacement = new byte[48];
		Array.Copy(original, 32, replacement, 0, 48);
		replacement[4] ^= 0xFF;  // falls in block 32 (relative_offset 0)
		replacement[20] ^= 0xAA; // falls in block 48 (relative_offset 16)

		using var origStream = new MemoryStream(original);
		var blocks = HeadlessPatchUtility.Compute16ByteDiffBlocks(
			origStream,
			[new HeadlessPatchUtility.ReplacementRegion(@"system\config_sku.xml", 32, replacement)]);

		Assert.Equal(2, blocks.Count);
		Assert.Equal(32, blocks[0].Offset);
		Assert.Equal(0, blocks[0].RelativeOffset);
		Assert.Equal("system/config_sku.xml", blocks[0].EntryPath);
		Assert.Equal(48, blocks[1].Offset);
		Assert.Equal(16, blocks[1].RelativeOffset);
		Assert.NotEqual(blocks[0].BeforeHex, blocks[0].AfterHex);

		var json = HeadlessPatchUtility.FormatPatchJson("aaa", "bbb", blocks);
		Assert.Contains("\"dat_original\": \"aaa\"", json);
		Assert.Contains("\"relative_patches\"", json);
	}
}

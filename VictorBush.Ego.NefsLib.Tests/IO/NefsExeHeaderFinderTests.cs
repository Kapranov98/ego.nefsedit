// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using VictorBush.Ego.NefsLib.Header;
using VictorBush.Ego.NefsLib.Header.Version150;
using VictorBush.Ego.NefsLib.Header.Version160;
using VictorBush.Ego.NefsLib.IO;
using VictorBush.Ego.NefsLib.Progress;
using Xunit;

namespace VictorBush.Ego.NefsLib.Tests.IO;

public class NefsExeHeaderFinderTests
{
	[Fact]
	public async Task FindHeadersAsync_Version160EntireExeWithLargeZeroRegions_FindsOffsets()
	{
		// Construct a synthetic 8 MB non-PE binary with zero-padded regions,
		// a NeFS 1.6.0 primary TOC at 0x100000 and writeable tables at 0x600000.
		const int exeSize = 8 * 1024 * 1024;
		const int primaryOffset = 0x100000;
		const int secondaryOffset = 0x600000;
		var exe = new byte[exeSize];

		// 2 entries: entry 0 = directory "localisation" (FirstChild = 1, FirstDuplicate = 0),
		// entry 1 = file "test.lng" (Start = 0x8000, FirstChild = 1, FirstDuplicate = 1)
		const int count = 2;
		const int entriesOff = 256;
		const int sharedOff = entriesOff + count * 20;
		const int namesOff = sharedOff + count * 20;
		var namesBytes = Encoding.ASCII.GetBytes("localisation\0test.lng\0game.dat\0");
		var blocksOff = namesOff + namesBytes.Length;
		var volumeOff = blocksOff + 8;
		var tocSize = volumeOff + 16;

		Encoding.ASCII.GetBytes("NeFS").CopyTo(exe, primaryOffset);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 100), (uint)tocSize);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 104), (uint)NefsVersion.Version160);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 108), count);

		BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(primaryOffset + 128), 1); // NumVolumes
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 136), entriesOff);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 144), sharedOff);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 152), namesOff);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 156), (uint)blocksOff);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + 160), (uint)volumeOff);

		// Entry 0 (dir): Start=0, FirstBlock=0xFFFFFFFF, SharedInfo=0
		BinaryPrimitives.WriteUInt64LittleEndian(exe.AsSpan(primaryOffset + entriesOff), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + entriesOff + 8), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + entriesOff + 12), NefsConstants.NoBlocksIndex);

		// Entry 1 (file): Start=0x8000, SharedInfo=1, FirstBlock=0
		BinaryPrimitives.WriteUInt64LittleEndian(exe.AsSpan(primaryOffset + entriesOff + 20), 0x8000);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + entriesOff + 28), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + entriesOff + 32), 0);

		// Shared 0: Parent=0, FirstChild=1, NameOffset=0, Size=0, FirstDuplicate=0
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 4), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 8), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 12), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 16), 0);

		// Shared 1: Parent=0, FirstChild=1, NameOffset=13, Size=100, FirstDuplicate=1
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 20), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 24), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 28), 13);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 32), 100);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + sharedOff + 36), 1);

		namesBytes.CopyTo(exe, primaryOffset + namesOff);

		// VolumeInfo: Size=0x10000, NameOffset=22 ("game.dat"), DataOffset=0x8000
		BinaryPrimitives.WriteUInt64LittleEndian(exe.AsSpan(primaryOffset + volumeOff), 0x10000);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + volumeOff + 8), 22);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(primaryOffset + volumeOff + 12), 0x8000);

		// Writeable entry 0: Volume=0, Flags=Directory
		BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(secondaryOffset), 0);
		BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(secondaryOffset + 2), (ushort)NefsTocEntryFlags150.Directory);
		// Writeable entry 1: Volume=0, Flags=LastSibling
		BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(secondaryOffset + 4), 0);
		BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(secondaryOffset + 6), (ushort)NefsTocEntryFlags150.LastSibling);

		// Writeable shared 0: NextSibling=0, PatchedEntry=0
		// Writeable shared 1: NextSibling=1, PatchedEntry=1
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(secondaryOffset + 8), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(secondaryOffset + 12), 0);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(secondaryOffset + 16), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(secondaryOffset + 20), 1);

		var fs = new MockFileSystem();
		fs.AddFile(@"C:\game\F1_25.exe", new MockFileData(exe));
		var finder = new NefsExeHeaderFinder(fs);

		var sources = await finder.FindHeadersAsync(@"C:\game\F1_25.exe", @"C:\game", true, new NefsProgress());

		Assert.Single(sources);
		Assert.Equal(primaryOffset, sources[0].PrimaryOffset);
		Assert.Equal(secondaryOffset, sources[0].SecondaryOffset);
		Assert.Equal(@"C:\game\game.dat", sources[0].DataFilePath);
	}
}

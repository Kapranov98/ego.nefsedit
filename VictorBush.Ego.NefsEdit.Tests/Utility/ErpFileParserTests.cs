// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.IO;
using System.Text;
using VictorBush.Ego.NefsEdit.Utility;
using Xunit;

namespace VictorBush.Ego.NefsEdit.Tests.Utility;

public class ErpFileParserTests
{
	[Fact]
	public void ParseHeader_ValidErpk_ReturnsResourcesAndFragments()
	{
		using var ms = new MemoryStream();
		ms.Write("ERPK"u8);
		ms.Write(new byte[0x20 - 4]); // padding up to 0x20
		WriteU64LE(ms, 0x200);        // data offset
		ms.Write(new byte[0x30 - 0x28]);
		WriteU32LE(ms, 1);            // numResources
		WriteU32LE(ms, 0);

		var nameBytes = Encoding.UTF8.GetBytes("eaid://test/font.font\0");
		WriteU32LE(ms, 0);
		WriteU16LE(ms, (ushort)nameBytes.Length);
		ms.Write(nameBytes);
		ms.Write(new byte[16]);

		WriteU32LE(ms, 0);
		ms.WriteByte(1); // 1 fragment

		ms.Write("FMTA"u8);
		WriteU64LE(ms, 0x100); // off_rel
		WriteU64LE(ms, 4096);  // uncomp_sz
		WriteU32LE(ms, 0);
		ms.WriteByte(0x10);    // comp_type (zstd)
		WriteU64LE(ms, 1024);  // packed_sz
		ms.Write(new byte[16]);

		var data = ms.ToArray();
		Assert.True(ErpFileParser.IsErpFile(data));

		var (dataOffset, resources) = ErpFileParser.ParseHeader(data);
		Assert.Equal(0x200UL, dataOffset);
		Assert.Single(resources);
		Assert.Equal("eaid://test/font.font", resources[0].Name);
		Assert.Single(resources[0].Fragments);
		Assert.Equal("FMTA", resources[0].Fragments[0].Type);
		Assert.Equal(4096UL, resources[0].Fragments[0].UncompressedSize);
		Assert.Equal(1024UL, resources[0].Fragments[0].PackedSize);
		Assert.Equal((byte)0x10, resources[0].Fragments[0].CompressionType);
	}

	private static void WriteU16LE(Stream s, ushort v)
	{
		Span<byte> b = stackalloc byte[2];
		BinaryPrimitives.WriteUInt16LittleEndian(b, v);
		s.Write(b);
	}

	private static void WriteU32LE(Stream s, uint v)
	{
		Span<byte> b = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32LittleEndian(b, v);
		s.Write(b);
	}

	private static void WriteU64LE(Stream s, ulong v)
	{
		Span<byte> b = stackalloc byte[8];
		BinaryPrimitives.WriteUInt64LittleEndian(b, v);
		s.Write(b);
	}
}

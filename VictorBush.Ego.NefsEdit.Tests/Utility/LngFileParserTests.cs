// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.Text;
using VictorBush.Ego.NefsEdit.Utility;
using Xunit;

namespace VictorBush.Ego.NefsEdit.Tests.Utility;

public class LngFileParserTests
{
	[Fact]
	public void Parse_ValidLngtWithUtf8_ReturnsExpectedEntries()
	{
		var data = BuildLngt(
		[
			("lng_hello", "Привет"),
			("lng_track", "Monza"),
		]);

		Assert.True(LngFileParser.IsLngFile(data));

		var entries = LngFileParser.Parse(data);
		Assert.Equal(2, entries.Count);
		Assert.Equal((1, "lng_hello", "Привет"), (entries[0].Index, entries[0].Key, entries[0].Value));
		Assert.Equal((2, "lng_track", "Monza"), (entries[1].Index, entries[1].Key, entries[1].Value));
	}

	[Fact]
	public void Parse_InvalidMagic_Throws()
	{
		Assert.False(LngFileParser.IsLngFile("NOTL"u8));
		Assert.Throws<InvalidDataException>(() => LngFileParser.Parse("NOTL1234"u8));
	}

	private static byte[] BuildLngt((string Key, string Value)[] rows)
	{
		using var keysBuf = new MemoryStream();
		using var valsBuf = new MemoryStream();
		var offsets = new List<(uint KeyOff, uint ValOff)>(rows.Length);

		foreach (var (key, value) in rows)
		{
			var kOff = (uint)keysBuf.Position;
			keysBuf.Write(Encoding.UTF8.GetBytes(key));
			keysBuf.WriteByte(0);

			var vOff = (uint)valsBuf.Position;
			valsBuf.Write(Encoding.UTF8.GetBytes(value));
			valsBuf.WriteByte(0);

			offsets.Add((kOff, vOff));
		}

		var keysBytes = keysBuf.ToArray();
		var valsBytes = valsBuf.ToArray();

		using var ms = new MemoryStream();
		ms.Write("LNGT"u8);
		WriteU32BE(ms, 0); // placeholder for total size

		// HSHS & HSHT empty sections
		ms.Write("HSHS"u8);
		WriteU32BE(ms, 0);
		ms.Write("HSHT"u8);
		WriteU32BE(ms, 0);

		// SIDA: section size = count * 8, followed by 4-byte count, then pairs
		ms.Write("SIDA"u8);
		WriteU32BE(ms, (uint)(rows.Length * 8));
		WriteU32BE(ms, (uint)rows.Length);
		foreach (var (kOff, vOff) in offsets)
		{
			WriteU32BE(ms, kOff);
			WriteU32BE(ms, vOff);
		}

		// SIDB
		ms.Write("SIDB"u8);
		WriteU32BE(ms, (uint)keysBytes.Length);
		ms.Write(keysBytes);

		// LNGB
		ms.Write("LNGB"u8);
		WriteU32BE(ms, (uint)valsBytes.Length);
		ms.Write(valsBytes);

		var result = ms.ToArray();
		BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4, 4), (uint)result.Length);
		return result;
	}

	private static void WriteU32BE(Stream s, uint value)
	{
		Span<byte> buf = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32BigEndian(buf, value);
		s.Write(buf);
	}
}

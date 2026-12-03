// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace VictorBush.Ego.NefsEdit.Utility;

/// <summary>
/// Read-only parser for EGO engine LNGT localization files.
/// </summary>
internal static class LngFileParser
{
	internal readonly record struct LngEntry(int Index, string Key, string Value);

	public static bool IsLngFile(ReadOnlySpan<byte> data)
	{
		return data.Length >= 8 &&
			data[0] == (byte)'L' &&
			data[1] == (byte)'N' &&
			data[2] == (byte)'G' &&
			data[3] == (byte)'T';
	}

	public static List<LngEntry> Parse(ReadOnlySpan<byte> data)
	{
		if (!IsLngFile(data))
		{
			throw new InvalidDataException("Not a valid LNGT file.");
		}

		var totalSize = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
		if (totalSize != data.Length)
		{
			throw new InvalidDataException($"LNGT size mismatch: header={totalSize}, actual={data.Length}.");
		}

		var sections = new Dictionary<string, (int Offset, int Size, int DataStart)>(StringComparer.Ordinal);
		var pos = 8;
		foreach (var expectedTag in new[] { "HSHS", "HSHT", "SIDA", "SIDB", "LNGB" })
		{
			if (pos + 8 > data.Length)
			{
				throw new InvalidDataException($"Truncated section header for {expectedTag}.");
			}

			var tag = Encoding.ASCII.GetString(data.Slice(pos, 4));
			if (tag != expectedTag)
			{
				throw new InvalidDataException($"Expected section '{expectedTag}', found '{tag}'.");
			}

			var size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos + 4, 4)));
			var extra = expectedTag == "SIDA" ? 4 : 0;
			var dataStart = pos + 8 + extra;
			if (dataStart < 0 || dataStart + size > data.Length)
			{
				throw new InvalidDataException($"Section '{expectedTag}' exceeds file bounds.");
			}

			sections[expectedTag] = (pos, size, dataStart);
			pos = dataStart + size;
		}

		if (pos != data.Length)
		{
			throw new InvalidDataException("Unexpected trailing bytes after LNGB section.");
		}

		var sida = sections["SIDA"];
		var count = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(sida.Offset + 8, 4)));
		if (sida.Size != count * 8)
		{
			throw new InvalidDataException($"SIDA section size {sida.Size} does not match count {count}.");
		}

		var sidb = sections["SIDB"];
		var lngb = sections["LNGB"];
		var keysSpan = data.Slice(sidb.DataStart, sidb.Size);
		var valsSpan = data.Slice(lngb.DataStart, lngb.Size);

		var entries = new List<LngEntry>(count);
		for (var i = 0; i < count; i++)
		{
			var pair = data.Slice(sida.DataStart + i * 8, 8);
			var keyOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(pair.Slice(0, 4)));
			var valOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(pair.Slice(4, 4)));
			var key = ReadNullTerminatedUtf8(keysSpan, keyOffset);
			var value = ReadNullTerminatedUtf8(valsSpan, valOffset);
			entries.Add(new LngEntry(i + 1, key, value));
		}

		return entries;
	}

	private static string ReadNullTerminatedUtf8(ReadOnlySpan<byte> section, int offset)
	{
		if (offset < 0 || offset >= section.Length)
		{
			throw new InvalidDataException($"String offset {offset} out of range (length {section.Length}).");
		}

		var slice = section.Slice(offset);
		var nullIdx = slice.IndexOf((byte)0);
		if (nullIdx < 0)
		{
			throw new InvalidDataException($"Unterminated UTF-8 string at offset {offset}.");
		}

		return Encoding.UTF8.GetString(slice.Slice(0, nullIdx));
	}
}

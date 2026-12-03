// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace VictorBush.Ego.NefsEdit.Utility;

/// <summary>
/// Read-only parser for EGO ERPK resource package headers.
/// </summary>
internal static class ErpFileParser
{
	internal readonly record struct ErpFragment(string Type, ulong RelativeOffset, ulong UncompressedSize, byte CompressionType, ulong PackedSize);

	internal readonly record struct ErpResource(string Name, IReadOnlyList<ErpFragment> Fragments);

	public static bool IsErpFile(ReadOnlySpan<byte> data)
	{
		return data.Length >= 0x38 &&
			data[0] == (byte)'E' &&
			data[1] == (byte)'R' &&
			data[2] == (byte)'P' &&
			data[3] == (byte)'K';
	}

	public static (ulong DataOffset, List<ErpResource> Resources) ParseHeader(ReadOnlySpan<byte> data)
	{
		if (!IsErpFile(data))
		{
			throw new InvalidDataException("Not a valid ERPK file.");
		}

		var dataOffset = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(0x20, 8));
		var pos = 0x30;
		var numResources = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
		pos += 8;

		if (numResources > 1_000_000)
		{
			throw new InvalidDataException($"Unexpected ERPK resource count: {numResources}.");
		}

		var resources = new List<ErpResource>((int)Math.Min(numResources, 4096));
		for (uint r = 0; r < numResources; r++)
		{
			if (pos + 6 > data.Length)
			{
				throw new InvalidDataException("ERPK header truncated before resource table end.");
			}

			var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos + 4, 2));
			pos += 6;
			if (pos + nameLen + 16 + 5 > data.Length)
			{
				throw new InvalidDataException("ERPK resource entry truncated.");
			}

			var name = Encoding.UTF8.GetString(data.Slice(pos, nameLen)).TrimEnd('\0');
			pos += nameLen + 16;

			var fragCount = data[pos + 4];
			pos += 5;

			var fragments = new List<ErpFragment>(fragCount);
			for (var f = 0; f < fragCount; f++)
			{
				if (pos + 33 > data.Length)
				{
					throw new InvalidDataException("ERPK fragment table truncated.");
				}

				var ftype = Encoding.Latin1.GetString(data.Slice(pos, 4));
				var offRel = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(pos + 4, 8));
				var uncompSz = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(pos + 12, 8));
				var compType = data[pos + 24];
				var packedSz = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(pos + 25, 8));
				pos += 33;

				fragments.Add(new ErpFragment(ftype, offRel, uncompSz, compType, packedSz));
			}

			if (pos + 16 > data.Length)
			{
				throw new InvalidDataException("ERPK resource footer truncated.");
			}

			pos += 16;
			resources.Add(new ErpResource(name, fragments));
		}

		return (dataOffset, resources);
	}
}

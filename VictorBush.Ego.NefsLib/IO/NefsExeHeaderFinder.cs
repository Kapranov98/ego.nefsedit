// See LICENSE.txt for license information.

using System.Buffers.Binary;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using VictorBush.Ego.NefsLib.ArchiveSource;
using VictorBush.Ego.NefsLib.Header;
using VictorBush.Ego.NefsLib.Header.Version150;
using VictorBush.Ego.NefsLib.Header.Version160;
using VictorBush.Ego.NefsLib.Header.Version200;
using VictorBush.Ego.NefsLib.Progress;
using VictorBush.Ego.NefsLib.Utility;

namespace VictorBush.Ego.NefsLib.IO;

/// <inheritdoc />
public class NefsExeHeaderFinder : INefsExeHeaderFinder
{
	private static readonly ILogger Log = NefsLog.GetLogger();
	private static ReadOnlySpan<uint> FourCcValues => new[]
		{ NefsConstants.FourCc, BinaryPrimitives.ReverseEndianness(NefsConstants.FourCc) };
	private readonly IFileSystem fileSystem;

	public NefsExeHeaderFinder(IFileSystem fileSystem)
	{
		this.fileSystem = fileSystem;
	}

	/// <inheritdoc />
	public async Task<List<HeadlessSource>> FindHeadersAsync(string exePath, string dataFileDir, bool searchEntireExe,
		NefsProgress p)
	{
		const float findDataSectionWeight = 0.25f;
		const float findFourCcWeight = 0.05f;
		const float findWriteableOffsetWeight = 0.7f;
		var sources = new List<HeadlessSource>();

		// Load exe into memory
		var exeBytes = await this.fileSystem.File.ReadAllBytesAsync(exePath).ConfigureAwait(false);
		await using var exeStream = new MemoryStream(exeBytes);
		using var findDataSectionTask = p.BeginTask(findDataSectionWeight, "Finding '.data' section in exe");
		var (dataSectionStart, dataSectionEnd) = GetDataSectionRange(exeStream, searchEntireExe);
		findDataSectionTask.Dispose();

		// Search for headers and create strategies for each
		var strategies = new List<NefsExeHeaderFinderStrategy>();
		using var fourCcTask = p.BeginTask(findFourCcWeight, "Finding headers in exe");
		foreach (var fourCcOffset in GetFourCcOffsets(exeBytes, p))
		{
			// Check for cancel
			p.CancellationToken.ThrowIfCancellationRequested();

			// Try to read header intro
			try
			{
				var isLittleEndian = NefsConstants.FourCc ==
				                     BinaryPrimitives.ReadUInt32LittleEndian(exeBytes.AsSpan()[fourCcOffset..]);
				using var br = new EndianBinaryReader(exeStream, isLittleEndian);
				br.BaseStream.Seek(fourCcOffset, SeekOrigin.Begin);

				var intro = await br.ReadTocDataAsync<NefsTocHeaderA160>(p.CancellationToken).ConfigureAwait(false);
				var version = (NefsVersion)intro.Version;
				NefsExeHeaderFinderStrategy? strategy = version switch
				{
					NefsVersion.Version160 => new NefsExeHeaderFinderStrategy160(intro, fourCcOffset, isLittleEndian),
					NefsVersion.Version200 => new NefsExeHeaderFinderStrategy200(intro, fourCcOffset, isLittleEndian),
					_ => null
				};

				if (strategy is null)
				{
					continue;
				}

				strategies.Add(strategy);
			}
			catch (Exception)
			{
				// Failed to read header, so assume not a header
			}
		}

		fourCcTask.Dispose();

		// Find the writeable data offset
		// Ordered by the largest volume so that smaller writeable data isn't found within a larger one
		using var writeableDataTask = p.BeginTask(findWriteableOffsetWeight, "Finding writeable data offsets in exe");
		var foundWriteableRanges = new List<DataRange>();
		foreach (var strategy in strategies.OrderByDescending(x => x.TocSize))
		{
			using var _ = p.BeginSubTask(1f / strategies.Count);
			// Check for cancel
			p.CancellationToken.ThrowIfCancellationRequested();

			// Check for a known version number
			using var br = new EndianBinaryReader(exeStream, strategy.IsLittleEndian);

			// Try to read header intro
			try
			{
				// Read preliminary data
				var name = await strategy.ReadAsync(br, p).ConfigureAwait(false);
				if (string.IsNullOrWhiteSpace(name))
				{
					// Failed to get name
					Log.LogError($"Found a header at {strategy.FourCcOffset}, but could not read data file name.");
					continue;
				}

				// Find writeable data offset
				var dataSectionRange = new DataRange(
					dataSectionStart ?? 0,
					dataSectionEnd ?? exeBytes.Length);
				var writeableRange = strategy.FindWriteableDataOffset(exeBytes, dataSectionRange, foundWriteableRanges, p);
				if (writeableRange.Start == -1)
				{
					Log.LogError($"Found a header at {strategy.FourCcOffset}, but could not find writeable data.");
					continue;
				}

				// Create an archive source for this header
				var dataFilePath = Path.Combine(dataFileDir, name);
				var source = new HeadlessSource(dataFilePath, exePath,
					strategy.FourCcOffset,
					null,
					writeableRange.Start,
					null);
				sources.Add(source);
				foundWriteableRanges.Add(writeableRange);
				foundWriteableRanges.Sort();
			}
			catch (Exception)
			{
				// Failed to read header, so assume not a header
			}
		}

		return sources;
	}

	private (long? Start, long? End) GetDataSectionRange(MemoryStream exeStream, bool searchEntireExe)
	{
		if (searchEntireExe)
		{
			return (null, null);
		}

		long? dataSectionStart = null;
		long? dataSectionEnd = null;
		try
		{
			if (PeHelper.Identify(exeStream))
			{
				var dataSection = PeHelper.GetSectionDataInfo(exeStream, ".data");
				dataSectionStart = Convert.ToInt64(dataSection?.Position);
				dataSectionEnd = dataSectionStart + Convert.ToInt64(dataSection?.Size);
			}
			else if (ElfHelper.Identify(exeStream))
			{
				var dataSection = ElfHelper.GetSectionDataInfo(exeStream, ".data");
				dataSectionStart = Convert.ToInt64(dataSection?.Position);
				dataSectionEnd = dataSectionStart + Convert.ToInt64(dataSection?.Size);
			}
			else if (MachOHelper.Identify(exeStream))
			{
				var dataSection = MachOHelper.GetSectionDataInfo(exeStream, "__data");
				dataSectionStart = Convert.ToInt64(dataSection?.Position);
				dataSectionEnd = dataSectionStart + Convert.ToInt64(dataSection?.Size);
			}
		}
		catch
		{
			Log.LogError("Failed to find data section offset; using 0 as offset.");
		}

		return (dataSectionStart, dataSectionEnd);
	}

	private static List<int> GetFourCcOffsets(byte[] buffer, NefsProgress p)
    {
        var uintSpan = MemoryMarshal.Cast<byte, uint>(buffer);
        var positions = new List<int>();

        int pos;
        var offset = 0;
        while ((pos = uintSpan.IndexOfAny(FourCcValues)) != -1)
        {
	        p.CancellationToken.ThrowIfCancellationRequested();
	        positions.Add((offset + pos) * sizeof(uint));
	        var nextStart = pos + 1;
	        offset += nextStart;
	        uintSpan = uintSpan[nextStart..];
        }

        return positions;
    }

    private readonly record struct DataRange(long Start, long End) : IComparable<DataRange>
    {
	    public int CompareTo(DataRange other)
	    {
		    return Start.CompareTo(other.Start);
	    }

	    public bool Overlaps(DataRange other)
	    {
		    return Start < other.End && End > other.Start;
	    }
    }

    private abstract class NefsExeHeaderFinderStrategy
    {
	    public int FourCcOffset { get; }

	    public bool IsLittleEndian { get; }

	    public long TocSize { get; }

	    public long WriteableDataSize { get; protected set; }

	    public NefsExeHeaderFinderStrategy(NefsTocHeaderA160 intro, int fourCcOffset, bool isLittleEndian)
	    {
		    IsLittleEndian = isLittleEndian;
		    FourCcOffset = fourCcOffset;
		    TocSize = intro.TocSize;
	    }

	    public abstract ValueTask<string> ReadAsync(EndianBinaryReader reader, NefsProgress p);

	    /// <summary>
	    /// Find the writeable data in an exe using a zero-allocation span scan.
	    /// </summary>
	    /// <returns>The writeable data range, or -1 if not found.</returns>
	    public DataRange FindWriteableDataOffset(
		    ReadOnlySpan<byte> exeBytes,
		    DataRange sectionRange,
		    IReadOnlyList<DataRange> foundWriteableRanges,
		    NefsProgress p)
	    {
		    var pos = Math.Max(0L, sectionRange.Start);
		    var limit = Math.Min((long)exeBytes.Length, sectionRange.End) - WriteableDataSize;
		    var iterations = 0;

		    while (pos <= limit)
		    {
			    if ((iterations++ & 0xFFFF) == 0)
			    {
				    p.CancellationToken.ThrowIfCancellationRequested();
			    }

			    var adjusted = OverlapAdjust(pos, WriteableDataSize, foundWriteableRanges);
			    if (adjusted != pos)
			    {
				    pos = adjusted;
				    continue;
			    }

			    var slice = exeBytes.Slice((int)pos, (int)WriteableDataSize);
			    if (ValidateWriteableData(slice))
			    {
				    return new DataRange(pos, pos + WriteableDataSize);
			    }

			    pos += NefsTocEntryWriteable160.ByteCount;
		    }

		    return new DataRange(-1, -1);

		    static long OverlapAdjust(long currentPos, long writeableSize, IReadOnlyList<DataRange> ranges)
		    {
			    var end = currentPos + writeableSize;
			    for (var i = 0; i < ranges.Count; i++)
			    {
				    var r = ranges[i];
				    if (currentPos < r.End && end > r.Start)
				    {
					    currentPos = r.End;
					    end = currentPos + writeableSize;
				    }
			    }

			    return currentPos;
		    }
	    }

	    protected static ushort ReadU16(ReadOnlySpan<byte> span, int offset, bool isLittleEndian) =>
		    isLittleEndian
			    ? BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset, 2))
			    : BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));

	    protected static uint ReadU32(ReadOnlySpan<byte> span, int offset, bool isLittleEndian) =>
		    isLittleEndian
			    ? BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(offset, 4))
			    : BinaryPrimitives.ReadUInt32BigEndian(span.Slice(offset, 4));

	    protected abstract bool ValidateWriteableData(ReadOnlySpan<byte> candidate);

	    protected async ValueTask<string> ReadFileName(
		    EndianBinaryReader reader,
		    uint nameTableStart,
		    uint volumeTableStart,
		    NefsProgress p)
	    {
		    // Find file name of volume info
		    reader.BaseStream.Seek(FourCcOffset + volumeTableStart, SeekOrigin.Begin);
		    var volInfo = await reader.ReadTocDataAsync<NefsTocVolumeInfo150>(p.CancellationToken)
			    .ConfigureAwait(false);
		    reader.BaseStream.Seek(FourCcOffset + nameTableStart + volInfo.NameOffset, SeekOrigin.Begin);

		    // Read 256 bytes - this is overkill, probably won't have a filename that big
		    var nameBytes = new byte[256];
		    await reader.BaseStream.ReadExactlyAsync(nameBytes, p.CancellationToken).ConfigureAwait(false);

		    return StringHelper.TryReadNullTerminatedAscii(nameBytes);
	    }

	    protected static ValueTask<T[]> ReadTocEntriesAsync<T>(
		    EndianBinaryReader reader,
		    long offset,
		    int size,
		    NefsProgress p)
		    where T : unmanaged, INefsTocData<T>
	    {
		    reader.BaseStream.Seek(offset, SeekOrigin.Begin);
		    var numEntries = size / T.ByteCount;
		    var entries = new T[numEntries];
		    var readTask = reader.ReadTocEntriesAsync(entries.AsMemory(), p.CancellationToken);
		    return readTask.IsCompletedSuccessfully ? new ValueTask<T[]>(entries) : Awaited(readTask);

		    async ValueTask<T[]> Awaited(ValueTask task)
		    {
			    await task.ConfigureAwait(false);
			    return entries;
		    }
	    }
    }

    private class NefsExeHeaderFinderStrategy160 : NefsExeHeaderFinderStrategy
    {
	    private static readonly int FlagMask =
		    Enum.GetValuesAsUnderlyingType<NefsTocEntryFlags150>().Cast<ushort>().Sum(x => x);
	    private NefsTocHeaderB160 toc;
	    private IReadOnlyList<NefsTocEntry160> entries;
	    private IReadOnlyList<NefsTocSharedEntryInfo160> entryInfos;
	    private int probeIndex;

	    public NefsExeHeaderFinderStrategy160(NefsTocHeaderA160 intro, int fourCcOffset, bool isLittleEndian)
		    : base(intro, fourCcOffset, isLittleEndian)
	    {
		    this.entries = [];
		    this.entryInfos = [];
	    }

	    public override async ValueTask<string> ReadAsync(EndianBinaryReader reader, NefsProgress p)
	    {
		    reader.BaseStream.Seek(FourCcOffset + NefsTocHeaderA160.ByteCount, SeekOrigin.Begin);
		    var toc = await reader.ReadTocDataAsync<NefsTocHeaderB160>(p.CancellationToken)
			    .ConfigureAwait(false);
		    this.toc = toc;
		    var name = await ReadFileName(reader, toc.NameTableStart, toc.VolumeInfoTableStart, p).ConfigureAwait(false);

		    this.entries = await ReadTocEntriesAsync<NefsTocEntry160>(reader, FourCcOffset + toc.EntryTableStart,
			    Convert.ToInt32(toc.SharedEntryInfoTableStart - toc.EntryTableStart), p).ConfigureAwait(false);
		    this.entryInfos = await ReadTocEntriesAsync<NefsTocSharedEntryInfo160>(reader, FourCcOffset + toc.SharedEntryInfoTableStart,
			    Convert.ToInt32(toc.NameTableStart - toc.SharedEntryInfoTableStart), p).ConfigureAwait(false);
		    WriteableDataSize = this.entries.Count * NefsTocEntryWriteable160.ByteCount +
		                        this.entryInfos.Count * NefsTocSharedEntryInfoWriteable160.ByteCount;
		    this.probeIndex = SelectProbeIndex();
		    return name;
	    }

	    private int SelectProbeIndex()
	    {
		    var fallback = -1;
		    for (var i = 0; i < this.entries.Count; i++)
		    {
			    var entry = this.entries[i];
			    if (entry.SharedInfo >= (uint)this.entryInfos.Count)
			    {
				    continue;
			    }

			    var info = this.entryInfos[(int)entry.SharedInfo];
			    if (info.FirstChild != info.FirstDuplicate || info.FirstDuplicate != (uint)i)
			    {
				    return i;
			    }

			    if (fallback < 0 && entry.Start != 0)
			    {
				    fallback = i;
			    }
		    }

		    return fallback >= 0 ? fallback : 0;
	    }

	    protected override bool ValidateWriteableData(ReadOnlySpan<byte> candidate)
	    {
		    if (this.entries.Count == 0)
		    {
			    return true;
		    }

		    var sharedTableBase = this.entries.Count * NefsTocEntryWriteable160.ByteCount;
		    if (!IsEntryValid(candidate, sharedTableBase, this.probeIndex))
		    {
			    return false;
		    }

		    for (var i = 0; i < this.entries.Count; ++i)
		    {
			    if (i != this.probeIndex && !IsEntryValid(candidate, sharedTableBase, i))
			    {
				    return false;
			    }
		    }

		    return true;
	    }

	    private bool IsEntryValid(ReadOnlySpan<byte> candidate, int sharedTableBase, int i)
	    {
		    var entry = this.entries[i];
		    if (entry.SharedInfo >= (uint)this.entryInfos.Count)
		    {
			    return false;
		    }

		    var weOff = i * NefsTocEntryWriteable160.ByteCount;
		    var volume = ReadU16(candidate, weOff, IsLittleEndian);
		    var flagsVal = ReadU16(candidate, weOff + 2, IsLittleEndian);
		    if (volume >= this.toc.NumVolumes || (flagsVal & FlagMask) != flagsVal)
		    {
			    return false;
		    }

		    var entryInfo = this.entryInfos[(int)entry.SharedInfo];
		    var firstDup = entryInfo.FirstDuplicate;
		    var flags = (NefsTocEntryFlags150)flagsVal;
		    var fDir = flags.HasFlag(NefsTocEntryFlags150.Directory);
		    if (!((fDir && entry.Start == 0) || (!fDir && entryInfo.FirstChild == firstDup)))
		    {
			    return false;
		    }

		    if (!flags.HasFlag(NefsTocEntryFlags150.Duplicated) && firstDup != i)
		    {
			    return false;
		    }

		    if (!flags.HasFlag(NefsTocEntryFlags150.Patched))
		    {
			    var weiOff = sharedTableBase + (int)entry.SharedInfo * NefsTocSharedEntryInfoWriteable160.ByteCount + 4;
			    var patchedEntry = ReadU32(candidate, weiOff, IsLittleEndian);
			    if (patchedEntry != firstDup)
			    {
				    return false;
			    }
		    }

		    return true;
	    }
    }

    private class NefsExeHeaderFinderStrategy200 : NefsExeHeaderFinderStrategy
    {
	    private static readonly int FlagMask =
		    Enum.GetValuesAsUnderlyingType<NefsTocEntryFlags200>().Cast<ushort>().Sum(x => x);
	    private NefsTocHeaderB200 toc;
	    private IReadOnlyList<NefsTocEntry160> entries;
	    private IReadOnlyList<NefsTocSharedEntryInfo160> entryInfos;
	    private int probeIndex;

	    public NefsExeHeaderFinderStrategy200(NefsTocHeaderA160 intro, int fourCcOffset, bool isLittleEndian)
		    : base(intro, fourCcOffset, isLittleEndian)
	    {
		    this.entries = [];
		    this.entryInfos = [];
	    }

	    public override async ValueTask<string> ReadAsync(EndianBinaryReader reader, NefsProgress p)
	    {
		    reader.BaseStream.Seek(FourCcOffset + NefsTocHeaderA160.ByteCount, SeekOrigin.Begin);
		    var toc = await reader.ReadTocDataAsync<NefsTocHeaderB200>(p.CancellationToken)
			    .ConfigureAwait(false);
		    this.toc = toc;
		    var name = await ReadFileName(reader, toc.NameTableStart, toc.VolumeInfoTableStart, p).ConfigureAwait(false);

		    this.entries = await ReadTocEntriesAsync<NefsTocEntry160>(reader, FourCcOffset + toc.EntryTableStart,
			    Convert.ToInt32(toc.SharedEntryInfoTableStart - toc.EntryTableStart), p).ConfigureAwait(false);
		    this.entryInfos = await ReadTocEntriesAsync<NefsTocSharedEntryInfo160>(reader, FourCcOffset + toc.SharedEntryInfoTableStart,
			    Convert.ToInt32(toc.NameTableStart - toc.SharedEntryInfoTableStart), p).ConfigureAwait(false);
		    WriteableDataSize = this.entries.Count * NefsTocEntryWriteable160.ByteCount +
		                        this.entryInfos.Count * NefsTocSharedEntryInfoWriteable160.ByteCount;
		    this.probeIndex = SelectProbeIndex();
		    return name;
	    }

	    private int SelectProbeIndex()
	    {
		    var fallback = -1;
		    for (var i = 0; i < this.entries.Count; i++)
		    {
			    var entry = this.entries[i];
			    if (entry.SharedInfo >= (uint)this.entryInfos.Count)
			    {
				    continue;
			    }

			    var info = this.entryInfos[(int)entry.SharedInfo];
			    if (info.FirstChild != info.FirstDuplicate || info.FirstDuplicate != (uint)i)
			    {
				    return i;
			    }

			    if (fallback < 0 && entry.Start != 0)
			    {
				    fallback = i;
			    }
		    }

		    return fallback >= 0 ? fallback : 0;
	    }

	    protected override bool ValidateWriteableData(ReadOnlySpan<byte> candidate)
	    {
		    if (this.entries.Count == 0)
		    {
			    return true;
		    }

		    var sharedTableBase = this.entries.Count * NefsTocEntryWriteable160.ByteCount;
		    if (!IsEntryValid(candidate, sharedTableBase, this.probeIndex))
		    {
			    return false;
		    }

		    for (var i = 0; i < this.entries.Count; ++i)
		    {
			    if (i != this.probeIndex && !IsEntryValid(candidate, sharedTableBase, i))
			    {
				    return false;
			    }
		    }

		    return true;
	    }

	    private bool IsEntryValid(ReadOnlySpan<byte> candidate, int sharedTableBase, int i)
	    {
		    var entry = this.entries[i];
		    if (entry.SharedInfo >= (uint)this.entryInfos.Count)
		    {
			    return false;
		    }

		    var weOff = i * NefsTocEntryWriteable160.ByteCount;
		    var volume = ReadU16(candidate, weOff, IsLittleEndian);
		    var flagsVal = ReadU16(candidate, weOff + 2, IsLittleEndian);
		    if (volume >= this.toc.NumVolumes || (flagsVal & FlagMask) != flagsVal)
		    {
			    return false;
		    }

		    var entryInfo = this.entryInfos[(int)entry.SharedInfo];
		    var firstDup = entryInfo.FirstDuplicate;
		    var flags = (NefsTocEntryFlags200)flagsVal;
		    var fDir = flags.HasFlag(NefsTocEntryFlags200.IsDirectory);
		    if (!((fDir && entry.Start == 0) || (!fDir && entryInfo.FirstChild == firstDup)))
		    {
			    return false;
		    }

		    if (!flags.HasFlag(NefsTocEntryFlags200.IsDuplicated) && firstDup != i)
		    {
			    return false;
		    }

		    var weiOff = sharedTableBase + (int)entry.SharedInfo * NefsTocSharedEntryInfoWriteable160.ByteCount + 4;
		    var patchedEntry = ReadU32(candidate, weiOff, IsLittleEndian);
		    return patchedEntry == firstDup;
	    }
    }
}

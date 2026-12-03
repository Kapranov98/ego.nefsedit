// See LICENSE.txt for license information.

using System.IO;
using System.Text;
using VictorBush.Ego.NefsEdit.Utility;
using Xunit;

namespace VictorBush.Ego.NefsEdit.Tests.Utility;

public class ModPackageExporterTests
{
	[Fact]
	public void PatchConfigSkuBytes_ReplacesSameLengthSku_PreservesLength()
	{
		var xml = "<Config><Product Name=\"2025_release\" /></Config>";
		var orig = Encoding.UTF8.GetBytes(xml);

		var patched = ModPackageExporter.PatchConfigSkuBytes(orig, "2025_release", "2025_russian");
		Assert.Equal(orig.Length, patched.Length);
		Assert.Equal("<Config><Product Name=\"2025_russian\" /></Config>", Encoding.UTF8.GetString(patched));
	}

	[Fact]
	public void PatchConfigSkuBytes_MismatchedLength_Throws()
	{
		var orig = Encoding.UTF8.GetBytes("<Product Name=\"2025_release\" />");
		Assert.Throws<InvalidDataException>(() =>
			ModPackageExporter.PatchConfigSkuBytes(orig, "2025_release", "short"));
	}

	[Fact]
	public void FormatModPackageJson_IncludesPatchesAndLooseFiles()
	{
		var json = ModPackageExporter.FormatModPackageJson(
			"Test Mod",
			"orig_sha",
			"inst_sha",
			[new HeadlessPatchUtility.PatchBlock(192, 192, "system/config_sku.xml", "00", "11")],
			[new ModPackageExporter.LooseFileEntry("payload/localisation/2025_russian/language_eng.lng", "localisation/2025_russian/language_eng.lng", "abc")]);

		Assert.Contains("\"package_name\": \"Test Mod\"", json);
		Assert.Contains("\"loose_files\"", json);
		Assert.Contains("localisation/2025_russian/language_eng.lng", json);
	}

	[Fact]
	public void WritePatcherExecutable_ProducesValidPeBinary()
	{
		var tmp = Path.Combine(Path.GetTempPath(), $"nefs-patcher-test-{Guid.NewGuid():N}.exe");
		try
		{
			ModPackageExporter.WritePatcherExecutable(tmp);
			Assert.True(File.Exists(tmp));
			var bytes = File.ReadAllBytes(tmp);
			Assert.True(bytes.Length > 4096);
			Assert.Equal((byte)'M', bytes[0]);
			Assert.Equal((byte)'Z', bytes[1]);
		}
		finally
		{
			if (File.Exists(tmp))
			{
				File.Delete(tmp);
			}
		}
	}
}

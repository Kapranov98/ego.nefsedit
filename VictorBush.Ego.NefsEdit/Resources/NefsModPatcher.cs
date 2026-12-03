using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NefsModPatcher
{
	internal static class Program
	{
		[STAThread]
		static void Main()
		{
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(false);
			Application.Run(new PatcherForm());
		}
	}

	internal sealed class PatchOp
	{
		public long Offset;
		public byte[] Before;
		public byte[] After;
		public string Entry;
	}

	internal sealed class LooseFileOp
	{
		public string Source;
		public string Target;
		public string Sha256;
	}

	internal sealed class PatchManifest
	{
		public string PackageName;
		public string DatOriginal;
		public string DatInstalled;
		public List<PatchOp> Patches = new List<PatchOp>();
		public List<PatchOp> RelativePatches = new List<PatchOp>();
		public List<LooseFileOp> LooseFiles = new List<LooseFileOp>();
	}

	internal sealed class NefsEntry
	{
		public string Path;
		public long Offset;
		public int Size;
	}

	internal sealed class PatcherForm : Form
	{
		private readonly string baseDir;
		private readonly string manifestPath;
		private PatchManifest manifest;
		private TextBox gameDirBox;
		private Label statusLabel;
		private Button installBtn;
		private Button restoreBtn;
		private TextBox logBox;
		private string activeGameDir;
		private List<PatchOp> resolvedPatches;
		private string resolvedOrigSha;
		private string resolvedInstSha;
		private bool canInstall;
		private bool canRestore;

		public PatcherForm()
		{
			this.baseDir = AppDomain.CurrentDomain.BaseDirectory;
			this.manifestPath = Path.Combine(this.baseDir, "patch.json");

			Text = "NeFS Mod Patcher";
			ClientSize = new Size(580, 400);
			MinimumSize = new Size(520, 360);
			StartPosition = FormStartPosition.CenterScreen;
			Font = new Font("Segoe UI", 9F);

			var dirLabel = new Label { Text = "Game folder (containing game.dat):", Location = new Point(14, 14), AutoSize = true };
			this.gameDirBox = new TextBox { Location = new Point(14, 36), Width = 452, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
			var browseBtn = new Button { Text = "Browse...", Location = new Point(474, 34), Width = 92, Height = 26, Anchor = AnchorStyles.Top | AnchorStyles.Right };
			browseBtn.Click += OnBrowseClick;

			this.statusLabel = new Label { Text = "Loading patch.json...", Location = new Point(14, 70), Width = 552, Height = 36, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

			this.installBtn = new Button { Text = "Install Patch", Location = new Point(14, 112), Width = 140, Height = 32, Enabled = false };
			this.installBtn.Click += OnInstallClick;

			this.restoreBtn = new Button { Text = "Restore Original", Location = new Point(164, 112), Width = 140, Height = 32, Enabled = false };
			this.restoreBtn.Click += OnRestoreClick;

			this.logBox = new TextBox
			{
				Location = new Point(14, 156),
				Width = 552,
				Height = 230,
				Multiline = true,
				ReadOnly = true,
				ScrollBars = ScrollBars.Vertical,
				Font = new Font("Consolas", 9F),
				Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
			};

			Controls.Add(dirLabel);
			Controls.Add(this.gameDirBox);
			Controls.Add(browseBtn);
			Controls.Add(this.statusLabel);
			Controls.Add(this.installBtn);
			Controls.Add(this.restoreBtn);
			Controls.Add(this.logBox);

			LoadManifest();
		}

		private void Log(string line)
		{
			this.logBox.AppendText(line + Environment.NewLine);
		}

		private void LoadManifest()
		{
			try
			{
				if (!File.Exists(this.manifestPath))
				{
					this.statusLabel.Text = "Error: patch.json not found next to NefsModPatcher.exe.";
					return;
				}

				var json = File.ReadAllText(this.manifestPath, Encoding.UTF8);
				var ser = new JavaScriptSerializer { MaxJsonLength = 16777216 };
				var root = ser.DeserializeObject(json) as Dictionary<string, object>;
				if (root == null) throw new InvalidDataException("Invalid patch.json.");

				var m = new PatchManifest();
				m.PackageName = Str(root, "package_name", "NeFS Mod Patch");
				m.DatOriginal = Str(root, "dat_original", "").ToLowerInvariant();
				m.DatInstalled = Str(root, "dat_installed", "").ToLowerInvariant();

				object rawPatches;
				if (root.TryGetValue("patches", out rawPatches) && rawPatches is IEnumerable)
				{
					foreach (Dictionary<string, object> p in (IEnumerable)rawPatches)
					{
						m.Patches.Add(new PatchOp
						{
							Offset = Convert.ToInt64(p["offset"]),
							Before = Hex(Str(p, "before", "")),
							After = Hex(Str(p, "after", ""))
						});
					}
				}

				object rawRel;
				if (root.TryGetValue("relative_patches", out rawRel) && rawRel is IEnumerable)
				{
					foreach (Dictionary<string, object> p in (IEnumerable)rawRel)
					{
						m.RelativePatches.Add(new PatchOp
						{
							Entry = Str(p, "entry", ""),
							Before = Hex(Str(p, "before", "")),
							After = Hex(Str(p, "after", ""))
						});
					}
				}

				object rawLoose;
				if (root.TryGetValue("loose_files", out rawLoose) && rawLoose is IEnumerable)
				{
					foreach (Dictionary<string, object> lf in (IEnumerable)rawLoose)
					{
						m.LooseFiles.Add(new LooseFileOp
						{
							Source = Str(lf, "source", ""),
							Target = Str(lf, "target", ""),
							Sha256 = Str(lf, "sha256", "").ToLowerInvariant()
						});
					}
				}

				this.manifest = m;
				Text = m.PackageName;
				Log("Loaded patch.json: " + m.Patches.Count + " block patch(es), " + m.LooseFiles.Count + " loose file(s).");

				if (File.Exists(Path.Combine(this.baseDir, "game.dat")))
				{
					SetGameDir(this.baseDir);
				}
				else
				{
					this.statusLabel.Text = "Select the game folder containing game.dat.";
				}
			}
			catch (Exception ex)
			{
				this.statusLabel.Text = "Failed to load patch.json: " + ex.Message;
				Log("ERROR: " + ex);
			}
		}

		private void OnBrowseClick(object sender, EventArgs e)
		{
			using (var dlg = new FolderBrowserDialog())
			{
				dlg.Description = "Select the game folder (containing game.dat)";
				if (Directory.Exists(this.gameDirBox.Text)) dlg.SelectedPath = this.gameDirBox.Text;
				if (dlg.ShowDialog(this) == DialogResult.OK)
				{
					SetGameDir(dlg.SelectedPath);
				}
			}
		}

		private void SetGameDir(string dir)
		{
			this.activeGameDir = dir;
			this.gameDirBox.Text = dir;
			RefreshState();
		}

		private void RefreshState()
		{
			this.canInstall = false;
			this.canRestore = false;
			this.resolvedPatches = null;
			this.installBtn.Enabled = false;
			this.restoreBtn.Enabled = false;

			if (this.manifest == null || string.IsNullOrEmpty(this.activeGameDir)) return;

			var datPath = Path.Combine(this.activeGameDir, "game.dat");
			if (!File.Exists(datPath))
			{
				this.statusLabel.Text = "game.dat not found in selected folder.";
				return;
			}

			try
			{
				var currentSha = HashFile(datPath);
				Log("Current game.dat SHA-256: " + currentSha);

				if (currentSha == this.manifest.DatOriginal)
				{
					this.resolvedPatches = this.manifest.Patches;
					this.resolvedOrigSha = this.manifest.DatOriginal;
					this.resolvedInstSha = this.manifest.DatInstalled;
					this.canInstall = true;
					this.statusLabel.Text = "Ready to install (original game.dat verified).";
				}
				else if (currentSha == this.manifest.DatInstalled)
				{
					this.resolvedPatches = this.manifest.Patches;
					this.resolvedOrigSha = this.manifest.DatOriginal;
					this.resolvedInstSha = this.manifest.DatInstalled;
					this.canRestore = true;
					this.statusLabel.Text = "Patch is already installed.";
				}
				else
				{
					var exePath = Path.Combine(this.activeGameDir, "F1_25.exe");
					if (File.Exists(exePath) && this.manifest.RelativePatches.Count > 0 && TryResolveDynamic(datPath, exePath, currentSha))
					{
						if (currentSha == this.resolvedOrigSha)
						{
							this.canInstall = true;
							this.statusLabel.Text = "Ready to install (matched dynamically via F1_25.exe NeFS TOC).";
						}
						else if (currentSha == this.resolvedInstSha)
						{
							this.canRestore = true;
							this.statusLabel.Text = "Patch is installed (matched dynamically via F1_25.exe NeFS TOC).";
						}
					}
					else
					{
						this.statusLabel.Text = "game.dat does not match this patch version. No files modified.";
					}
				}
			}
			catch (Exception ex)
			{
				this.statusLabel.Text = "Check failed: " + ex.Message;
				Log("ERROR: " + ex);
			}

			this.installBtn.Enabled = this.canInstall;
			this.restoreBtn.Enabled = this.canRestore;
		}

		private bool TryResolveDynamic(string datPath, string exePath, string currentSha)
		{
			try
			{
				var toc = ParseEmbeddedNefsFromExe(exePath);
				if (toc == null) return false;
				var byPath = new Dictionary<string, NefsEntry>(StringComparer.OrdinalIgnoreCase);
				for (int i = 0; i < toc.Length; i++)
				{
					if (!byPath.ContainsKey(toc[i].Path)) byPath.Add(toc[i].Path, toc[i]);
				}

				var dat = File.ReadAllBytes(datPath);
				var resolved = new List<PatchOp>();
				for (int i = 0; i < this.manifest.RelativePatches.Count; i++)
				{
					var rule = this.manifest.RelativePatches[i];
					NefsEntry entry;
					if (!byPath.TryGetValue(rule.Entry.Replace('\\', '/'), out entry)) return false;
					if (entry.Offset < 0 || entry.Offset + entry.Size > dat.Length) return false;

					long foundOff = -1;
					int hits = 0;
					long start = entry.Offset;
					long end = entry.Offset + entry.Size;
					for (long p = start; p <= end - rule.Before.Length; p++)
					{
						if (Match(dat, p, rule.Before) || Match(dat, p, rule.After))
						{
							foundOff = p;
							hits++;
							if (hits > 1) return false;
						}
					}
					if (hits != 1) return false;

					resolved.Add(new PatchOp { Offset = foundOff, Before = rule.Before, After = rule.After, Entry = rule.Entry });
				}

				resolved.Sort(delegate(PatchOp a, PatchOp b) { return a.Offset.CompareTo(b.Offset); });
				var clean = (byte[])dat.Clone();
				for (int i = 0; i < resolved.Count; i++) Buffer.BlockCopy(resolved[i].Before, 0, clean, (int)resolved[i].Offset, resolved[i].Before.Length);
				var inst = (byte[])clean.Clone();
				for (int i = 0; i < resolved.Count; i++) Buffer.BlockCopy(resolved[i].After, 0, inst, (int)resolved[i].Offset, resolved[i].After.Length);

				var cleanSha = HashBytes(clean);
				var instSha = HashBytes(inst);
				if (currentSha != cleanSha && currentSha != instSha) return false;

				this.resolvedPatches = resolved;
				this.resolvedOrigSha = cleanSha;
				this.resolvedInstSha = instSha;
				return true;
			}
			catch
			{
				return false;
			}
		}

		private void OnInstallClick(object sender, EventArgs e)
		{
			if (!this.canInstall || this.resolvedPatches == null) return;
			try
			{
				AssertGameClosed();
				var datPath = Path.Combine(this.activeGameDir, "game.dat");
				var backupDir = Path.Combine(this.activeGameDir, ".nefs-patch-backup-" + this.resolvedOrigSha.Substring(0, 12));
				var backupDat = Path.Combine(backupDir, "game.dat");

				Directory.CreateDirectory(backupDir);
				if (!File.Exists(backupDat))
				{
					Log("Creating backup: " + backupDat);
					File.Copy(datPath, backupDat, false);
				}

				if (HashFile(backupDat) != this.resolvedOrigSha)
				{
					throw new InvalidDataException("Backup game.dat checksum mismatch; aborting.");
				}

				for (int i = 0; i < this.manifest.LooseFiles.Count; i++)
				{
					var lf = this.manifest.LooseFiles[i];
					var src = Path.Combine(this.baseDir, lf.Source.Replace('/', Path.DirectorySeparatorChar));
					var dst = Path.Combine(this.activeGameDir, lf.Target.Replace('/', Path.DirectorySeparatorChar));
					if (!File.Exists(src)) throw new FileNotFoundException("Missing payload file: " + src);
					Directory.CreateDirectory(Path.GetDirectoryName(dst));
					if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
					{
						File.Copy(src, dst, true);
					}
					if (!string.IsNullOrEmpty(lf.Sha256) && HashFile(dst) != lf.Sha256)
					{
						throw new InvalidDataException("Copied file checksum mismatch: " + lf.Target);
					}
					Log("Installed file: " + lf.Target);
				}

				ApplyPatches(datPath, this.resolvedPatches, true);
				var afterSha = HashFile(datPath);
				if (afterSha != this.resolvedInstSha)
				{
					File.Copy(backupDat, datPath, true);
					throw new InvalidDataException("Patched game.dat checksum mismatch; rolled back from backup.");
				}

				Log("Patched game.dat successfully (" + this.resolvedPatches.Count + " block(s)).");
				MessageBox.Show(this, "Patch installed successfully.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
				RefreshState();
			}
			catch (Exception ex)
			{
				Log("INSTALL FAILED: " + ex.Message);
				MessageBox.Show(this, "Install failed: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private void OnRestoreClick(object sender, EventArgs e)
		{
			if (!this.canRestore || this.resolvedPatches == null) return;
			try
			{
				AssertGameClosed();
				var datPath = Path.Combine(this.activeGameDir, "game.dat");
				var backupDir = Path.Combine(this.activeGameDir, ".nefs-patch-backup-" + this.resolvedOrigSha.Substring(0, 12));
				var backupDat = Path.Combine(backupDir, "game.dat");

				if (File.Exists(backupDat) && HashFile(backupDat) == this.resolvedOrigSha)
				{
					File.Copy(backupDat, datPath, true);
					Log("Restored game.dat from backup.");
				}
				else
				{
					ApplyPatches(datPath, this.resolvedPatches, false);
					Log("Reverted game.dat patches.");
				}

				if (HashFile(datPath) != this.resolvedOrigSha)
				{
					throw new InvalidDataException("Restored game.dat checksum mismatch.");
				}

				for (int i = 0; i < this.manifest.LooseFiles.Count; i++)
				{
					var lf = this.manifest.LooseFiles[i];
					var dst = Path.Combine(this.activeGameDir, lf.Target.Replace('/', Path.DirectorySeparatorChar));
					if (File.Exists(dst))
					{
						File.Delete(dst);
						Log("Removed installed file: " + lf.Target);
					}
					TryRemoveEmptyParents(Path.GetDirectoryName(dst), this.activeGameDir);
				}

				MessageBox.Show(this, "Original game files restored.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
				RefreshState();
			}
			catch (Exception ex)
			{
				Log("RESTORE FAILED: " + ex.Message);
				MessageBox.Show(this, "Restore failed: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private static void ApplyPatches(string datPath, List<PatchOp> patches, bool install)
		{
			using (var fs = File.Open(datPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
			{
				for (int i = 0; i < patches.Count; i++)
				{
					var p = patches[i];
					var expected = install ? p.Before : p.After;
					var write = install ? p.After : p.Before;
					var buf = new byte[expected.Length];
					fs.Position = p.Offset;
					int read = fs.Read(buf, 0, buf.Length);
					if (read != buf.Length || !Match(buf, 0, expected))
					{
						throw new InvalidDataException("Unexpected bytes at offset " + p.Offset);
					}
					fs.Position = p.Offset;
					fs.Write(write, 0, write.Length);
				}
				fs.Flush(true);
			}
		}

		private static void TryRemoveEmptyParents(string dir, string stopDir)
		{
			try
			{
				var root = Path.GetFullPath(stopDir).TrimEnd(Path.DirectorySeparatorChar);
				while (!string.IsNullOrEmpty(dir))
				{
					var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
					if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) break;
					if (!Directory.Exists(full) || Directory.GetFileSystemEntries(full).Length > 0) break;
					Directory.Delete(full);
					dir = Path.GetDirectoryName(full);
				}
			}
			catch { }
		}

		private static void AssertGameClosed()
		{
			if (Process.GetProcessesByName("F1_25").Length > 0 || Process.GetProcessesByName("F1_25_dx12").Length > 0)
			{
				throw new IOException("Please close F1 25 before patching or restoring.");
			}
		}

		private static string Str(Dictionary<string, object> d, string key, string fallback)
		{
			object v;
			return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : fallback;
		}

		private static byte[] Hex(string hex)
		{
			var b = new byte[hex.Length / 2];
			for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return b;
		}

		private static bool Match(byte[] b, long pos, byte[] v)
		{
			if (pos < 0 || pos > b.Length - v.Length) return false;
			for (int i = 0; i < v.Length; i++) if (b[pos + i] != v[i]) return false;
			return true;
		}

		private static string HashFile(string path)
		{
			using (var fs = File.OpenRead(path))
			using (var sha = SHA256.Create())
			{
				return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
			}
		}

		private static string HashBytes(byte[] bytes)
		{
			using (var sha = SHA256.Create())
			{
				return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
			}
		}

		private static NefsEntry[] ParseEmbeddedNefsFromExe(string exePath)
		{
			var b = File.ReadAllBytes(exePath);
			var candidates = new List<NefsEntry[]>();
			for (int i = 0; i <= b.Length - 256; i++)
			{
				if (b[i] != 78 || b[i + 1] != 101 || b[i + 2] != 70 || b[i + 3] != 83) continue;
				var parsed = TryParseTocAt(b, i);
				if (parsed != null) candidates.Add(parsed);
			}
			return candidates.Count == 1 ? candidates[0] : null;
		}

		private static NefsEntry[] TryParseTocAt(byte[] b, int basePos)
		{
			try
			{
				uint tocU = BitConverter.ToUInt32(b, basePos + 100);
				uint ver = BitConverter.ToUInt32(b, basePos + 104);
				uint countU = BitConverter.ToUInt32(b, basePos + 108);
				if (tocU < 256 || tocU > 16777216 || (long)basePos + tocU > b.Length) return null;
				if (ver != 0x10600 && ver != 0x10500) return null;
				if (countU < 1 || countU > 262144) return null;
				int toc = (int)tocU, count = (int)countU;
				int entriesOff = checked((int)BitConverter.ToUInt32(b, basePos + 136));
				int sharedOff = checked((int)BitConverter.ToUInt32(b, basePos + 144));
				int namesOff = checked((int)BitConverter.ToUInt32(b, basePos + 152));
				int blocksOff = checked((int)BitConverter.ToUInt32(b, basePos + 156));
				int volumeOff = checked((int)BitConverter.ToUInt32(b, basePos + 160));
				if (entriesOff < 256 || (long)entriesOff + (long)count * 20 > toc) return null;
				if (sharedOff < entriesOff + count * 20 || (long)sharedOff + (long)count * 20 > toc) return null;
				if (namesOff < sharedOff + count * 20 || namesOff >= toc) return null;
				if (blocksOff <= namesOff || blocksOff > toc || volumeOff < blocksOff || volumeOff > toc) return null;

				bool allZero = true;
				for (int k = 0; k < 32; k++) if (b[basePos + 4 + k] != 0) { allZero = false; break; }
				if (!allZero)
				{
					var hashed = new byte[toc - 32];
					Buffer.BlockCopy(b, basePos, hashed, 0, 4);
					Buffer.BlockCopy(b, basePos + 36, hashed, 4, toc - 36);
					using (var sha = SHA256.Create())
					{
						var digest = sha.ComputeHash(hashed);
						for (int k = 0; k < 32; k++) if (digest[k] != b[basePos + 4 + k]) return null;
					}
				}

				int namesLimit = basePos + blocksOff;
				var sharedNames = new string[count];
				var sharedParents = new int[count];
				for (int s = 0; s < count; s++)
				{
					int sp = basePos + sharedOff + s * 20;
					sharedParents[s] = BitConverter.ToInt32(b, sp);
					int nameRel = BitConverter.ToInt32(b, sp + 8);
					sharedNames[s] = ReadAsciiZ(b, basePos + namesOff + nameRel, namesLimit);
				}

				var result = new NefsEntry[count];
				for (int n = 0; n < count; n++)
				{
					int ep = basePos + entriesOff + n * 20;
					ulong startU = BitConverter.ToUInt64(b, ep);
					int si = BitConverter.ToInt32(b, ep + 8);
					if (si < 0 || si >= count || startU > (ulong)Int64.MaxValue) return null;
					int size = BitConverter.ToInt32(b, basePos + sharedOff + si * 20 + 12);
					if (size < 0) return null;
					result[n] = new NefsEntry
					{
						Path = BuildPath(sharedNames, sharedParents, si),
						Offset = (long)startU,
						Size = size
					};
				}
				return result;
			}
			catch
			{
				return null;
			}
		}

		private static string ReadAsciiZ(byte[] b, int offset, int limitEnd)
		{
			if (offset < 0 || offset >= limitEnd || limitEnd > b.Length) throw new InvalidDataException("Name out of range.");
			int end = offset;
			while (end < limitEnd && end - offset < 512 && b[end] != 0) end++;
			if (end >= limitEnd || end - offset >= 512) throw new InvalidDataException("Unterminated name.");
			return Encoding.ASCII.GetString(b, offset, end - offset);
		}

		private static string BuildPath(string[] names, int[] parents, int startShared)
		{
			var leaf = names[startShared].Replace('\\', '/').Trim('/');
			if (leaf.IndexOf('/') >= 0) return leaf;
			var segs = new List<string> { leaf };
			var seen = new HashSet<int> { startShared };
			int cur = startShared;
			for (int hop = 0; hop < 16; hop++)
			{
				int p = parents[cur];
				if (p < 0 || p >= names.Length || p == cur || !seen.Add(p)) break;
				var pName = names[p].Replace('\\', '/').Trim('/');
				if (string.IsNullOrEmpty(pName)) break;
				segs.Add(pName);
				cur = p;
			}
			segs.Reverse();
			return string.Join("/", segs.ToArray());
		}
	}
}

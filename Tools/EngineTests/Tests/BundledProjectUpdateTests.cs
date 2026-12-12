using System;
using System.IO;
using System.Linq;
using DLS.Description;
using DLS.SaveSystem;
using NUnit.Framework;

namespace DLS.Tests
{
	// A player who has an example from an older version gets the new one, without losing theirs.
	public class BundledProjectUpdateTests
	{
		// The stamp of an example folder, read the way the game reads it from Resources.
		internal static string StampOfFolder(string folder)
		{
			string project = File.ReadAllText(Path.Combine(folder, "ProjectDescription.json"));
			string[] chips = Directory.GetFiles(Path.Combine(folder, "Chips"), "*.json").Select(File.ReadAllText).ToArray();
			string programsFolder = Path.Combine(folder, "Programs");
			(string, string)[] programs = Directory.Exists(programsFolder)
				? Directory.GetFiles(programsFolder, "*.txt").Select(path => (Path.GetFileName(path), File.ReadAllText(path))).ToArray()
				: Array.Empty<(string, string)>();
			return BundledProjectInstaller.Stamp(project, chips, programs);
		}

		static string Current(string name) => StampOfFolder(SavedChips.ProjectFolder(name));

		string name;
		string projectJson;
		string[] chipJsons;
		(string, string)[] programs;

		[SetUp]
		public void SetUp()
		{
			name = "Update test " + Guid.NewGuid().ToString("N").Substring(0, 8);
			string folder = SavedChips.ProjectFolder("Clock");
			projectJson = File.ReadAllText(Path.Combine(folder, "ProjectDescription.json"));
			chipJsons = Directory.GetFiles(Path.Combine(folder, "Chips"), "*.json").Select(File.ReadAllText).ToArray();
			programs = Array.Empty<(string, string)>();
		}

		[TearDown]
		public void TearDown()
		{
			foreach (string dir in Directory.GetDirectories(SavePaths.ProjectsPath, name + "*")) Directory.Delete(dir, true);
			if (Directory.Exists(SavePaths.DeletedProjectsPath))
			{
				foreach (string dir in Directory.GetDirectories(SavePaths.DeletedProjectsPath, name + "*")) Directory.Delete(dir, true);
			}
		}

		[Test]
		public void StampIgnoresLineEndingsAndFileOrder()
		{
			string a = BundledProjectInstaller.Stamp("{\n}", new[] { "x\n1", "y" }, new[] { ("p.txt", "A\nB") });
			string b = BundledProjectInstaller.Stamp("\uFEFF{\r\n}", new[] { "y", "x\r\n1" }, new[] { ("p.txt", "A\r\nB") });
			Assert.AreEqual(a, b);
			Assert.AreNotEqual(a, BundledProjectInstaller.Stamp("{\n}", new[] { "x\n2", "y" }, new[] { ("p.txt", "A\nB") }));
		}

		// 1.0.0 remembered examples by name only: those are taken to be the 1.0.0 examples.
		[Test]
		public void ExamplesFromBeforeStampsAreThoseOf100()
		{
			Assert.AreEqual("abc", BundledProjectInstaller.InstalledStamp(new[] { "Basics", "Clock@abc" }, "Clock"));
			Assert.IsNull(BundledProjectInstaller.InstalledStamp(new[] { "Basics" }, "Computer"));
			Assert.AreEqual(16, BundledProjectInstaller.InstalledStamp(new[] { "Computer" }, "Computer").Length);
			// Basics and Clock did not change since 1.0.0: players keep their copies.
			Assert.AreEqual(Current("Basics"), BundledProjectInstaller.InstalledStamp(new[] { "Basics" }, "Basics"));
			Assert.AreEqual(Current("Clock"), BundledProjectInstaller.InstalledStamp(new[] { "Clock" }, "Clock"));
		}

		[Test]
		public void UnchangedCopyIsReplacedAndKeptInTheDeletedProjects()
		{
			Assert.IsTrue(BundledProjectInstaller.Install(name, projectJson, chipJsons, programs));
			File.WriteAllText(Path.Combine(SavePaths.GetProjectPath(name), "marker"), "old");

			Assert.IsNull(BundledProjectInstaller.Update(name, projectJson, chipJsons, programs));

			Assert.IsFalse(File.Exists(Path.Combine(SavePaths.GetProjectPath(name), "marker")), "the new example is in place");
			Assert.IsTrue(Directory.GetDirectories(SavePaths.DeletedProjectsPath, name + "*").Any(dir => File.Exists(Path.Combine(dir, "marker"))), "the old copy can be got back");
			Assert.AreEqual(name, Loader.LoadProjectDescription(name).ProjectName);
		}

		[Test]
		public void ChangedCopyStaysUnderAnotherName()
		{
			Assert.IsTrue(BundledProjectInstaller.Install(name, projectJson, chipJsons, programs));
			ProjectDescription edited = Loader.LoadProjectDescription(name);
			edited.CreationTime = DateTime.Now.AddDays(-3); // saved by the player since
			edited.LastSaveTime = DateTime.Now;
			File.WriteAllText(SavePaths.GetProjectDescriptionPath(name), Serializer.SerializeProjectDescription(edited));
			File.WriteAllText(Path.Combine(SavePaths.GetProjectPath(name), "marker"), "mine");

			string kept = BundledProjectInstaller.Update(name, projectJson, chipJsons, programs);

			Assert.AreEqual(name + " (old)", kept);
			Assert.IsTrue(File.Exists(Path.Combine(SavePaths.GetProjectPath(kept), "marker")));
			Assert.AreEqual(kept, Loader.LoadProjectDescription(kept).ProjectName);
			Assert.IsFalse(File.Exists(Path.Combine(SavePaths.GetProjectPath(name), "marker")));

			// The next update keeps both older copies.
			File.WriteAllText(Path.Combine(SavePaths.GetProjectPath(name), "marker"), "mine too");
			ProjectDescription again = Loader.LoadProjectDescription(name);
			again.CreationTime = DateTime.Now.AddDays(-1);
			File.WriteAllText(SavePaths.GetProjectDescriptionPath(name), Serializer.SerializeProjectDescription(again));
			Assert.AreEqual(name + " (old 2)", BundledProjectInstaller.Update(name, projectJson, chipJsons, programs));
			Assert.IsTrue(File.Exists(Path.Combine(SavePaths.GetProjectPath(name + " (old)"), "marker")));
		}

		[Test]
		public void DamagedCopyIsKeptToo()
		{
			Assert.IsTrue(BundledProjectInstaller.Install(name, projectJson, chipJsons, programs));
			File.WriteAllText(SavePaths.GetProjectDescriptionPath(name), "{ broken");

			string kept = BundledProjectInstaller.Update(name, projectJson, chipJsons, programs);

			Assert.AreEqual(name + " (old)", kept);
			Assert.AreEqual("{ broken", File.ReadAllText(SavePaths.GetProjectDescriptionPath(kept)));
			Assert.DoesNotThrow(() => Loader.LoadProjectDescription(name));
		}

		[Test]
		public void DeletedExampleStaysDeleted()
		{
			Assert.IsNull(BundledProjectInstaller.Update(name, projectJson, chipJsons, programs));
			Assert.IsFalse(Loader.ProjectExists(name));
		}

		[Test, Explicit]
		public void PrintStamps()
		{
			string root = Environment.GetEnvironmentVariable("REWIRED_EXAMPLES") ?? Path.GetDirectoryName(SavedChips.ProjectFolder("Basics"));
			foreach (string name in BundledProjectInstaller.ProjectNames) Console.WriteLine($"STAMP (\"{name}\", \"{StampOfFolder(Path.Combine(root, name))}\"),");
		}
	}
}

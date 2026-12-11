using System.IO;
using UnityEngine;

namespace DLS.Tests
{
	// Where the tests find their input files. The instructions and programs of
	// the example processors (Examples) and saved chips to test with (Chips) live next to the tests, outside the Unity project, so Unity never imports them.
	public static class TestPaths
	{
		public static string Examples => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "EngineTests", "Fixtures", "Examples"));
		public static string Chips => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "EngineTests", "Fixtures", "Chips"));
	}
}

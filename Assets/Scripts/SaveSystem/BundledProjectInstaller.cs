using System;
using System.Collections.Generic;
using System.IO;
using DLS.Description;

namespace DLS.SaveSystem
{
	// Example projects that come with Rewired. Their files live in
	// Assets/Resources/BundledProjects/<name> (ProjectDescription.json, Chips/*.json and
	// Programs/*.txt: programs for the ROMs). They are made by Tools/ExampleBuilder.
	public static class BundledProjectInstaller
	{
		public const string ResourcesFolder = "BundledProjects";
		public static readonly string[] ProjectNames = { "Basics", "Clock", "Computer" };

		// Saves the project into the projects folder. Returns false, and changes nothing, if a
		// project with that name already exists.
		public static bool Install(string projectName, string projectJson, IEnumerable<string> chipJsons, IEnumerable<(string fileName, string text)> programs = null)
		{
			if (Loader.ProjectExists(projectName)) return false;

			ProjectDescription project = Serializer.DeserializeProjectDescription(projectJson);
			project.ProjectName = projectName;
			project.CreationTime = DateTime.Now;

			foreach (string chipJson in chipJsons)
			{
				Saver.SaveChip(Serializer.DeserializeChipDescription(chipJson), projectName);
			}

			if (programs != null)
			{
				string folder = Path.Combine(SavePaths.GetProjectPath(projectName), "Programs");
				foreach ((string fileName, string text) in programs)
				{
					Directory.CreateDirectory(folder);
					File.WriteAllText(Path.Combine(folder, fileName), text);
				}
			}

			// Saved last: a project only shows up in the list once its chips are in place.
			Saver.SaveProjectDescription(project);
			return true;
		}
	}
}

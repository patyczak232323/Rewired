using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using DLS.Description;
using DLS.SaveSystem;
using DLS.Simulation;
using UnityEngine;

namespace DLS.Game
{
	// Settings > Speed test: how many steps per second the example projects run on the
	// processor and on the graphics card. Only for the main menu, where no project is
	// simulating, because there is one simulation engine.
	public static class SpeedTest
	{
		const double WarmUpSeconds = 4;
		const double MeasureSeconds = 2;

		static Thread thread;
		static volatile bool stop;
		static volatile string report = string.Empty;

		public static bool Running => thread is { IsAlive: true };

		// What to show: the lines measured so far.
		public static string Report => report;

		public static string ReportPath => Path.Combine(SavePaths.AllData, "SpeedTest.txt");

		public static void Start(string device)
		{
			if (Running) return;
			Project.StopPreviousSimulationThread();

			string[] names = BundledProjectInstaller.ProjectNames;
			string[] projects = new string[names.Length];
			string[][] chips = new string[names.Length][];
			for (int i = 0; i < names.Length; i++)
			{
				string folder = $"{BundledProjectInstaller.ResourcesFolder}/{names[i]}";
				projects[i] = Resources.Load<TextAsset>($"{folder}/ProjectDescription").text;
				chips[i] = Resources.LoadAll<TextAsset>($"{folder}/Chips").Select(c => c.text).ToArray();
			}

			stop = false;
			report = "Measuring...";
			thread = new Thread(() => Run(names, projects, chips, device)) { IsBackground = true, Name = "SpeedTest" };
			thread.Start();
		}

		// Returns once the engine is free for a project.
		public static void Stop()
		{
			stop = true;
			if (Running) thread.Join(10000);
		}

		static void Run(string[] names, string[] projects, string[][] chips, string device)
		{
			StringBuilder lines = new();
			lines.AppendLine($"{"steps/s",-8}{"CPU",8}{"GPU",8}{"GPU ALL",9}");
			try
			{
				for (int i = 0; i < names.Length && !stop; i++)
				{
					string start = Serializer.DeserializeProjectDescription(projects[i]).StartupChipName;
					ChipDescription[] descriptions = chips[i].Select(Serializer.DeserializeChipDescription).ToArray();
					ChipDescription root = descriptions.Single(c => ChipDescription.NameMatch(c.Name, start));

					// CPU8's program ends in a jump to itself after some 40 steps; make it start over.
					foreach (SubChipDescription rom in descriptions.SelectMany(c => c.SubChips))
					{
						if (rom.InternalData?.Length > 11 && rom.InternalData[11] == 0xD80B) rom.InternalData[11] = 0xD800;
					}

					ChipLibrary library = new(descriptions, Array.Empty<ChipDescription>(), BuiltinChipCreator.CreateAllBuiltinChipDescriptions());

					report = lines + $"{names[i]}...";
					string cpu = Measure(root, library, string.Empty, false);
					string gpu = Measure(root, library, device, false);
					string all = Measure(root, library, device, true);
					if (stop) break;
					lines.AppendLine($"{names[i],-8}{cpu,8}{gpu,8}{all,9}");
				}

				if (!stop)
				{
					report = lines.ToString().TrimEnd();
					File.WriteAllText(ReportPath, $"{device}\n{report}\n");
				}
			}
			catch (Exception e)
			{
				report = "Failed: " + e.Message;
			}
			finally
			{
				RewiredEngine.Reset();
				GpuSimulator.SelectedDevice = Main.ActiveAppSettings.GpuSimulationDevice;
				GpuSimulator.Mode = (GpuMode)Main.ActiveAppSettings.GpuSimulationMode;
			}
		}

		static string Measure(ChipDescription description, ChipLibrary library, string device, bool everyGate)
		{
			RewiredEngine.Reset();
			SimChip root = RewiredEngine.BuildChip(description, library);
			DevPinInstance[] inputs = description.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			DevPinInstance clock = inputs.FirstOrDefault(p => p.Name == "CLK");
			GpuSimulator.SelectedDevice = device;
			GpuSimulator.Mode = everyGate ? GpuMode.EveryGate : GpuMode.Changes;
			RewiredEngine.StepsPerClockTransition = 1;

			int step = 0;
			double StepsPerSecond(double seconds)
			{
				int first = step;
				Stopwatch timer = Stopwatch.StartNew();
				while (!stop && timer.Elapsed.TotalSeconds < seconds)
				{
					if (clock != null) clock.Pin.PlayerInputState = (uint)(step & 1);
					step += RewiredEngine.RunSteps(root, inputs, null, clock != null ? 1 : 20);
				}

				return (step - first) / timer.Elapsed.TotalSeconds;
			}

			StepsPerSecond(WarmUpSeconds);
			double speed = StepsPerSecond(MeasureSeconds);
			if (device.Length > 0 && !GpuSimulator.IsRunningOnGpu) return "failed";
			return Math.Round(speed).ToString("0");
		}
	}
}

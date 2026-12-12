using System;
using DLS.Description;
using DLS.Game;
using Seb.Types;
using Seb.Vis;
using Seb.Vis.UI;
using UnityEngine;

namespace DLS.Graphics
{
	public static class PreferencesMenu
	{
		const float entrySpacing = 0.5f;
		const float menuWidth = MainMenu.SettingsWidth;
		const float verticalOffset = 22;

		public const int DisplayMode_Always = 0;
		public const int DisplayMode_OnHover = 1;
		public const int DisplayMode_TabToggle = 2;

		// Prefs_Snapping values, in the order of SnappingOptions.
		public const int Snapping_HoldCtrl = 0;
		public const int Snapping_IfGridShown = 1;
		public const int Snapping_Always = 2;

		static readonly string[] PinDisplayOptions =
		{
			"Always",
			"On Hover",
			"Tab to Toggle",
		};

		static readonly string[] GridDisplayOptions =
		{
			"Off",
			"On"
		};

		static readonly string[] SnappingOptions =
		{
			"Hold Ctrl",
			"If Grid Shown",
			"Always"
		};

		static readonly string[] StraightWireOptions =
		{
			"Hold Shift",
			"If Grid Shown",
			"Always"
		};

		// The same settings in phone words: a touch screen has no hover, Tab, Ctrl or Shift,
		// so those modes mean "on touch" or simply off there.
		static readonly string[] PinDisplayOptionsMobile = { "Always", "On Touch", "Off" };
		static readonly string[] SnappingOptionsMobile = { "Off", "If Grid Shown", "Always" };
		static readonly string[] StraightWireOptionsMobile = { "Off", "If Grid Shown", "Always" };

		static readonly string[] SimulationStatusOptions =
		{
			"Active",
			"Paused"
		};

		// Whether the clock speed is the one set for all projects or this project's own.
		static readonly string[] ClockScopeOptions =
		{
			"All Projects",
			"This Project"
		};

		const int ClockScope_AllProjects = 0;
		const int ClockScope_ThisProject = 1;

		static readonly Vector2 entrySize = new(menuWidth, DrawSettings.SelectorWheelHeight);
		public static readonly Vector2 settingFieldSize = new(entrySize.x * 0.42f, entrySize.y);

		// ---- State ----
		static readonly UIHandle ID_MainPinNames = new("PREFS_MainPinNames");
		static readonly UIHandle ID_ChipPinNames = new("PREFS_ChipPinNames");
		static readonly UIHandle ID_GridDisplay = new("PREFS_GridDisplay");
		static readonly UIHandle ID_Snapping = new("PREFS_Snapping");
		static readonly UIHandle ID_StraightWires = new("PREFS_StraightWires");
		static readonly UIHandle ID_SimStatus = new("PREFS_SimStatus");
		static readonly UIHandle ID_SimFrequencyField = new("PREFS_SimTickTarget");
		static readonly UIHandle ID_SimClockScope = new("PREFS_SimClockScope");

		static string showGridLabel => "Show grid" + CreateShortcutString(KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.ToggleGrid));
		static string simStatusLabel => "Sim Status" + CreateShortcutString(KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.SimulationPause));
		static readonly Func<string, bool> clockInputValidator = SimulationSpeed.IsValidPartialInput;
		// The clock field as it was filled in from the project, and the step rate it stood for.
		// That text always means that rate, so opening the menu (or typing the old value back)
		// never rounds the stored step rate.
		static string clockTextFromProject = string.Empty;
		static int clockTargetFromProject;
		static int clockScopeShown;

		static double simAvgTicksPerSec_delayedRefreshForUI;
		static float lastSimAvgTicksPerSecRefreshTime;
		static float lastSimTickRateSetTime;
		static ProjectDescription originalProjectDesc;
		static string currentSimSpeedString = string.Empty;
		static Color currentSimSpeedStringColour;


		public static void DrawMenu(Project project)
		{
			if (MobileUI.IsActive)
			{
				DrawMobileMenu(project);
				return;
			}

			//HandleKeyboardShortcuts();

			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;
			MenuHelper.DrawBackgroundOverlay();
			Draw.ID panelID = UI.ReservePanel();
			UpdateSimSpeedString(project);

			const int inputTextPad = 1;
			Color labelCol = Color.white;
			Vector2 topLeft = UI.Centre + new Vector2(-menuWidth / 2, verticalOffset);
			Vector2 labelPosCurr = topLeft;
			if (tab != Tab.Project)
			{
				DrawOtherTab(panelID, topLeft);
				return;
			}

			using (UI.BeginBoundsScope(true))
			{
				DrawTabs(topLeft);
				labelPosCurr = topLeft + Vector2.down * (TabsHeight + 0.4f);

				// ---- Draw settings ----
				DrawHeader("DISPLAY:");
				int mainPinNamesMode = DrawNextWheel("Show I/O pin names", PinDisplayOptions, ID_MainPinNames);
				int chipPinNamesMode = DrawNextWheel("Show chip pin names", PinDisplayOptions, ID_ChipPinNames);
				int gridDisplayMode = DrawNextWheel(showGridLabel, GridDisplayOptions, ID_GridDisplay);
				DrawHeader("EDITING:");
				int snappingMode = DrawNextWheel("Snap to grid", SnappingOptions, ID_Snapping);
				int straightWireMode = DrawNextWheel("Straight wires", StraightWireOptions, ID_StraightWires);

				DrawHeader("SIMULATION:");
				bool pauseSim = MenuHelper.LabeledOptionsWheel(simStatusLabel, labelCol, labelPosCurr, entrySize, ID_SimStatus, SimulationStatusOptions, settingFieldSize.x, true) == 1;
				AddSpacing();
				int clockScope = DrawNextWheel("Clock speed for", ClockScopeOptions, ID_SimClockScope);
				MenuHelper.LabeledInputField("Clock speed (Hz or MAX)", labelCol, labelPosCurr, entrySize, ID_SimFrequencyField, clockInputValidator, settingFieldSize.x, true);
				AddSpacing();
				// Draw current simulation speed
				Vector2 tickLabelRight = MenuHelper.DrawLabelSectionOfLabelInputPair(labelPosCurr, entrySize, "Clock speed now (Hz)", labelCol * 0.75f, true);
				UI.DrawPanel(tickLabelRight, settingFieldSize, RewiredUI.Surface, Anchor.CentreRight);
				UI.DrawText(currentSimSpeedString, theme.FontBold, theme.FontSizeRegular, tickLabelRight + new Vector2(inputTextPad - settingFieldSize.x, 0), Anchor.TextCentreLeft, currentSimSpeedStringColour);

				// Draw cancel/confirm buttons
				Vector2 buttonTopLeft = new(labelPosCurr.x, UI.PrevBounds.Bottom);
				MenuHelper.CancelConfirmResult result = MenuHelper.DrawCancelConfirmButtons(buttonTopLeft, menuWidth, true);

				// Draw menu background
				Bounds2D menuBounds = UI.GetCurrentBoundsScope();
				MenuHelper.DrawReservedMenuPanel(panelID, menuBounds);

				// ---- Handle changes ----
				int targetSimTicksPerSecond = HandleClockSpeed(project, clockScope);
				if (project.targetTicksPerSecond != targetSimTicksPerSecond || project.simPaused != pauseSim) lastSimTickRateSetTime = Time.time;

				// Assign changes immediately so can see them take effect in background
				project.description.Prefs_MainPinNamesDisplayMode = mainPinNamesMode;
				project.description.Prefs_ChipPinNamesDisplayMode = chipPinNamesMode;
				project.description.Prefs_GridDisplayMode = gridDisplayMode;
				project.description.Prefs_Snapping = snappingMode;
				project.description.Prefs_StraightWires = straightWireMode;
				project.description.Prefs_SimTargetStepsPerSecond = targetSimTicksPerSecond;
				project.description.Prefs_SimOwnClockSpeed = clockScope == ClockScope_ThisProject;
				project.description.Prefs_SimPaused = pauseSim;

				// Cancel / Confirm
				if (result == MenuHelper.CancelConfirmResult.Cancel)
				{
					// Restore original description
					project.description = originalProjectDesc;
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}
				else if (result == MenuHelper.CancelConfirmResult.Confirm)
				{
					// Save changes
					SaveSharedClockSpeed(clockScope);
					project.UpdateAndSaveProjectDescription(project.description);
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}
			}

			return;

			int DrawNextWheel(string label, string[] options, UIHandle id)
			{
				int index = MenuHelper.LabeledOptionsWheel(label, labelCol, labelPosCurr, entrySize, id, options, settingFieldSize.x, true);
				AddSpacing();
				return index;
			}

			void DrawHeader(string text)
			{
				labelPosCurr.y -= 0.45f;
				Bounds2D header = RewiredUI.DrawSectionHeader(text.TrimEnd(':'), labelPosCurr, menuWidth);
				labelPosCurr = header.BottomLeft + Vector2.down * entrySpacing;
			}

			void AddSpacing()
			{
				labelPosCurr.y -= entrySize.y + entrySpacing;
			}

		}


		// ---- Tabs: this project's settings, those for all projects, and the shortcuts ----

		enum Tab
		{
			Project,
			AllProjects,
			Shortcuts
		}

		const float TabsHeight = 2.6f;
		static Tab tab;
		static readonly string[] tabNames = { "THIS PROJECT", "ALL PROJECTS", "SHORTCUTS" };

		static void DrawTabs(Vector2 topLeft)
		{
			WheelSelectorTheme theme = DrawSettings.ActiveUITheme.OptionsWheel;
			theme.buttonTheme.fontSize *= 0.8f;
			Tab chosen = (Tab)UI.WheelSelector((int)tab, tabNames, topLeft, new Vector2(menuWidth, TabsHeight), theme, Anchor.TopLeft);
			if (chosen == tab) return;

			tab = chosen;
			if (tab == Tab.Project) UpdateUIFromDescription();
			else MainMenu.BeginEditingSettings();
		}

		static void DrawOtherTab(Draw.ID panelID, Vector2 topLeft)
		{
			// As tall as the screen allows: these tabs hold more than the project's own.
			topLeft.y = UI.Height - 2.5f;
			float height = UI.Height - 5;
			Vector2 closeSize = new(12, DrawSettings.ButtonHeight);
			Bounds2D area = Bounds2D.CreateFromTopLeftAndSize(topLeft, new Vector2(menuWidth, height));
			MenuHelper.DrawReservedMenuPanel(panelID, area);

			Tab shown = tab;
			DrawTabs(topLeft);
			Vector2 contentTopLeft = topLeft + Vector2.down * (TabsHeight + 1);
			float contentHeight = height - TabsHeight - closeSize.y - 2;
			if (shown == Tab.AllProjects) MainMenu.DrawSettingsBody(topLeft.x, contentTopLeft.y, area.Bottom + closeSize.y + 1);
			else MainMenu.DrawKeyBindingsList(contentTopLeft, new Vector2(menuWidth, contentHeight));

			bool close = UI.Button("CLOSE", DrawSettings.ActiveUITheme.ButtonTheme, area.BottomLeft, closeSize, true, false, false, Anchor.BottomLeft);
			if (KeyboardShortcuts.CancelShortcutTriggered)
			{
				if (MainMenu.IsCapturingShortcut) MainMenu.CancelShortcutCapture();
				else close = true;
			}

			if (!close) return;
			MainMenu.CancelShortcutCapture();
			// Nothing of the project's own was changed in these tabs since its tab was left.
			Project.ActiveProject.UpdateAndSaveProjectDescription(Project.ActiveProject.description);
			UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
		}

		static void DrawMobileMenu(Project project)
		{
			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;
			MenuHelper.DrawBackgroundOverlay();
			UpdateSimSpeedString(project);

			Rect safe = MobileUI.SafeRectUI;
			const float outerPad = 1.2f;
			const float gap = 1.2f;
			float top = safe.yMax - 7.1f;
			float bottom = safe.yMin + 1.0f;
			float usableWidth = safe.width - outerPad * 2f;
			// Upright there is only room for one column: simulation goes below display & editing.
			bool singleColumn = MobileUI.Portrait;
			float colWidth = singleColumn ? usableWidth : (usableWidth - gap) / 2f;
			float fieldWidth = colWidth * 0.43f;
			Vector2 mobileEntrySize = new(colWidth, 4.3f);
			Color labelCol = Color.white;

			Vector2 left = new(safe.xMin + outerPad, top);
			Vector2 right = new(left.x + colWidth + gap, top);

			DrawMobileHeader("DISPLAY & EDITING", ref left, colWidth);

			int mainPinNamesMode = DrawMobileWheel("I/O pin names", PinDisplayOptionsMobile, ID_MainPinNames, ref left);
			int chipPinNamesMode = DrawMobileWheel("Chip pin names", PinDisplayOptionsMobile, ID_ChipPinNames, ref left);
			int gridDisplayMode = DrawMobileWheel("Grid", GridDisplayOptions, ID_GridDisplay, ref left);
			int snappingMode = DrawMobileWheel("Snap to grid", SnappingOptionsMobile, ID_Snapping, ref left);
			int straightWireMode = DrawMobileWheel("Straight wires", StraightWireOptionsMobile, ID_StraightWires, ref left);
			if (singleColumn) right = left + Vector2.down * gap;

			DrawMobileHeader("SIMULATION", ref right, colWidth);

			bool pauseSim = MenuHelper.LabeledOptionsWheel(
				"Simulation",
				labelCol,
				right,
				mobileEntrySize,
				ID_SimStatus,
				SimulationStatusOptions,
				fieldWidth,
				true) == 1;
			Step(ref right);

			int clockScope = MenuHelper.LabeledOptionsWheel(
				"Speed for",
				labelCol,
				right,
				mobileEntrySize,
				ID_SimClockScope,
				ClockScopeOptions,
				fieldWidth,
				true);
			Step(ref right);

			MenuHelper.LabeledInputField(
				"Clock Hz or MAX",
				labelCol,
				right,
				mobileEntrySize,
				ID_SimFrequencyField,
				clockInputValidator,
				fieldWidth,
				true);
			Step(ref right);

			Vector2 currentRight = MenuHelper.DrawLabelSectionOfLabelInputPair(
				right,
				mobileEntrySize,
				"Clock now (Hz)",
				labelCol * 0.75f,
				true);
			UI.DrawPanel(currentRight, new Vector2(fieldWidth, mobileEntrySize.y), RewiredUI.Surface, Anchor.CentreRight);
			UI.DrawText(
				currentSimSpeedString,
				theme.FontBold,
				theme.FontSizeRegular,
				currentRight + new Vector2(1f - fieldWidth, 0),
				Anchor.TextCentreLeft,
				currentSimSpeedStringColour);
			Step(ref right);

			float buttonGap = 0.5f;
			float buttonWidth = (colWidth - buttonGap) / 2f;
			bool cancel = UI.Button(
				"CANCEL",
				theme.MenuPopupButtonTheme,
				right,
				new Vector2(buttonWidth, 5.2f),
				true,
				false,
				false,
				Anchor.TopLeft);
			bool apply = UI.Button(
				"APPLY",
				theme.MainMenuButtonTheme,
				right + Vector2.right * (buttonWidth + buttonGap),
				new Vector2(buttonWidth, 5.2f),
				true,
				false,
				false,
				Anchor.TopLeft);

			int targetTicks = HandleClockSpeed(project, clockScope);

			if (project.targetTicksPerSecond != targetTicks || project.simPaused != pauseSim)
				lastSimTickRateSetTime = Time.time;

			project.description.Prefs_MainPinNamesDisplayMode = mainPinNamesMode;
			project.description.Prefs_ChipPinNamesDisplayMode = chipPinNamesMode;
			project.description.Prefs_GridDisplayMode = gridDisplayMode;
			project.description.Prefs_Snapping = snappingMode;
			project.description.Prefs_StraightWires = straightWireMode;
			project.description.Prefs_SimTargetStepsPerSecond = targetTicks;
			project.description.Prefs_SimOwnClockSpeed = clockScope == ClockScope_ThisProject;
			project.description.Prefs_SimPaused = pauseSim;

			if (cancel || KeyboardShortcuts.CancelShortcutTriggered)
			{
				project.description = originalProjectDesc;
				UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
			}
			else if (apply || KeyboardShortcuts.ConfirmShortcutTriggered)
			{
				SaveSharedClockSpeed(clockScope);
				project.UpdateAndSaveProjectDescription(project.description);
				UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
			}

			void DrawMobileHeader(string text, ref Vector2 pos, float width)
			{
				Bounds2D header = RewiredUI.DrawSectionHeader(text, pos, width);
				pos = header.BottomLeft + Vector2.down * 0.55f;
			}

			int DrawMobileWheel(string label, string[] options, UIHandle id, ref Vector2 pos)
			{
				int value = MenuHelper.LabeledOptionsWheel(label, labelCol, pos, mobileEntrySize, id, options, fieldWidth, true);
				Step(ref pos);
				return value;
			}

			void Step(ref Vector2 pos)
			{
				pos.y -= mobileEntrySize.y + 0.55f;
			}
		}


		public static void OnMenuOpened()
		{
			originalProjectDesc = Project.ActiveProject.description;
			tab = Tab.Project;

			UpdateUIFromDescription();

			simAvgTicksPerSec_delayedRefreshForUI = Project.ActiveProject.simAvgTicksPerSec;
			lastSimAvgTicksPerSecRefreshTime = float.MinValue;
		}

		static void UpdateUIFromDescription()
		{
			// No need to update if not in menu
			if (UIDrawer.ActiveMenu != UIDrawer.MenuType.Preferences) return;

			ProjectDescription projDesc = Project.ActiveProject.description;

			// -- Wheels
			UI.GetWheelSelectorState(ID_MainPinNames).index = projDesc.Prefs_MainPinNamesDisplayMode;
			UI.GetWheelSelectorState(ID_ChipPinNames).index = projDesc.Prefs_ChipPinNamesDisplayMode;
			UI.GetWheelSelectorState(ID_GridDisplay).index = projDesc.Prefs_GridDisplayMode;
			UI.GetWheelSelectorState(ID_Snapping).index = projDesc.Prefs_Snapping;
			UI.GetWheelSelectorState(ID_StraightWires).index = projDesc.Prefs_StraightWires;
			UI.GetWheelSelectorState(ID_SimStatus).index = projDesc.Prefs_SimPaused ? 1 : 0;
			clockScopeShown = projDesc.Prefs_SimOwnClockSpeed == true ? ClockScope_ThisProject : ClockScope_AllProjects;
			UI.GetWheelSelectorState(ID_SimClockScope).index = clockScopeShown;
			// -- Input fields
			ShowClockSpeed(SimulationSpeed.FormatTarget(projDesc.Prefs_SimTargetStepsPerSecond, projDesc.Prefs_SimStepsPerClockTick), projDesc.Prefs_SimTargetStepsPerSecond);
		}

		static void ShowClockSpeed(string text, int target)
		{
			clockTextFromProject = text;
			clockTargetFromProject = target;
			UI.GetInputFieldState(ID_SimFrequencyField).SetText(text, false);
		}

		// The step rate the project runs at while the menu is open. Switching to "All Projects"
		// shows the speed set for all projects; switching to "This Project" starts from the
		// speed the project had of its own, or else from the one it runs at now.
		static int HandleClockSpeed(Project project, int clockScope)
		{
			if (clockScope != clockScopeShown)
			{
				clockScopeShown = clockScope;
				int perTick = project.stepsPerClockTransition;

				if (clockScope == ClockScope_AllProjects)
				{
					AppSettings settings = Main.ActiveAppSettings;
					ShowClockSpeed(SimulationSpeed.FormatShared(settings), SimulationSpeed.SharedTarget(settings, perTick));
				}
				else if (originalProjectDesc.Prefs_SimOwnClockSpeed == true)
				{
					int own = originalProjectDesc.Prefs_SimTargetStepsPerSecond;
					ShowClockSpeed(SimulationSpeed.FormatTarget(own, perTick), own);
				}
			}

			return TargetFromClockText(project, UI.GetInputFieldState(ID_SimFrequencyField).text);
		}

		// On confirm, a speed typed in for all projects goes into the app settings.
		static void SaveSharedClockSpeed(int clockScope)
		{
			if (clockScope != ClockScope_AllProjects) return;
			string text = UI.GetInputFieldState(ID_SimFrequencyField).text;
			if (text == clockTextFromProject || !SimulationSpeed.TryParseHz(text, out double hz, out bool max)) return;
			Main.SaveAppSettings(SimulationSpeed.WithShared(Main.ActiveAppSettings, hz, max));
		}

		public static void HandleKeyboardShortcuts()
		{
			bool inPrefsMenu = UIDrawer.ActiveMenu == UIDrawer.MenuType.Preferences;
			bool anyChange = false;

			if (KeyboardShortcuts.ToggleGridShortcutTriggered)
			{
				Project.ActiveProject.ToggleGridDisplay();
				anyChange = true;
			}

			if (KeyboardShortcuts.SimPauseToggleShortcutTriggered)
			{
				Project.ActiveProject.description.Prefs_SimPaused = !Project.ActiveProject.description.Prefs_SimPaused;
				anyChange = true;
			}

			if (anyChange)
			{
				if (inPrefsMenu) UpdateUIFromDescription();
				else Project.ActiveProject.SaveCurrentProjectDescription();
			}
		}

		static void UpdateSimSpeedString(Project project)
		{
			// Annoying if sim tick rate value flickers too much, so use slower refresh rate for ui
			// (but if sim target rate has been recently changed, update fast so doesn't feel laggy)
			bool slowModeSimUI = Time.time - lastSimTickRateSetTime > Project.SimulationPerformanceTimeWindowSec;
			const float slowModeRefreshDelay = 0.35f;
			const float fastModeRefreshDelay = 0.05f;
			float refreshDelay = slowModeSimUI ? slowModeRefreshDelay : fastModeRefreshDelay;

			if (Time.time > lastSimAvgTicksPerSecRefreshTime + refreshDelay || Project.ActiveProject.simPaused)
			{
				simAvgTicksPerSec_delayedRefreshForUI = project.simAvgTicksPerSec;
				lastSimAvgTicksPerSecRefreshTime = Time.time;
				currentSimSpeedString = project.simPaused ? "0" : SimulationSpeed.FormatHz(SimulationSpeed.ClockHz(simAvgTicksPerSec_delayedRefreshForUI, project.stepsPerClockTransition));
				currentSimSpeedStringColour = GetSimFrequencyErrorCol();
			}
		}

		// The step rate the clock field asks for. While the entry is empty or incomplete, the
		// project keeps the rate it has.
		static int TargetFromClockText(Project project, string text)
		{
			if (text == clockTextFromProject) return clockTargetFromProject;
			int current = project.description.Prefs_SimTargetStepsPerSecond;
			return SimulationSpeed.TryParse(text, project.stepsPerClockTransition, out int target) ? target : current;
		}

		public static bool ValidateIntegerInput(string s)
		{
			if (string.IsNullOrEmpty(s)) return true;
			if (s.Contains(" ")) return false;
			return int.TryParse(s, out _);
		}

		public static Color GetSimFrequencyErrorCol()
		{
			Color frequencyErrorCol = new(0.3f, 0.92f, 0.32f);

			if (Project.ActiveProject.simPaused)
			{
				frequencyErrorCol = new Color(1, 1, 1, 0.35f);
			}
			else if (SimulationSpeed.IsUnlimited(Project.ActiveProject.description.Prefs_SimTargetStepsPerSecond))
			{
				// No target to fall short of.
			}
			else
			{
				int simFreqError = Mathf.RoundToInt(Project.ActiveProject.targetTicksPerSecond - (float)Project.ActiveProject.simAvgTicksPerSec);
				if (simFreqError > 10) frequencyErrorCol = new Color(0.95f, 0.25f, 0.13f);
				else if (simFreqError > 5) frequencyErrorCol = new Color(1, 0.38f, 0.27f);
				else if (simFreqError > 2) frequencyErrorCol = new Color(1, 0.7f, 0.27f);
			}

			return frequencyErrorCol;
		}

		static string CreateShortcutString(string s) => UI.CreateColouredText("  " +s, new Color(1, 1, 1, 0.6f));
	}
}

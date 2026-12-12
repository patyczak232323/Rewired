using DLS.Description;
using Seb.Helpers;
using Seb.Vis.UI;
using UnityEngine;

namespace DLS.Game
{
	public static class KeyboardShortcuts
	{
		// ---- Main Menu shortcuts
		public static bool MainMenu_NewProjectShortcutTriggered => Triggered(ShortcutAction.MainMenuNewProject);
		public static bool MainMenu_OpenProjectShortcutTriggered => Triggered(ShortcutAction.MainMenuOpenProject);
		public static bool MainMenu_SettingsShortcutTriggered => Triggered(ShortcutAction.MainMenuSettings);
		public static bool MainMenu_QuitShortcutTriggered => Triggered(ShortcutAction.MainMenuQuit);

		// ---- Bottom Bar Menu shortcuts ----
		public static bool SaveShortcutTriggered => Triggered(ShortcutAction.Save);
		public static bool LibraryShortcutTriggered => Triggered(ShortcutAction.ChipLibrary);
		public static bool PreferencesShortcutTriggered => Triggered(ShortcutAction.Preferences);
		public static bool CreateNewChipShortcutTriggered => Triggered(ShortcutAction.CreateNewChip);
		public static bool QuitToMainMenuShortcutTriggered => Triggered(ShortcutAction.QuitToMainMenu);
		public static bool SearchShortcutTriggered => Triggered(ShortcutAction.Search);
		public static bool CommandPaletteShortcutTriggered => Triggered(ShortcutAction.CommandPalette);
		public static bool ShortcutsHelpShortcutTriggered => Triggered(ShortcutAction.ShortcutsHelp);
		public static bool TogglePartsPanelShortcutTriggered => Triggered(ShortcutAction.TogglePartsPanel);
		public static bool ToggleInspectorShortcutTriggered => Triggered(ShortcutAction.ToggleInspector);

		// ---- Editing shortcuts ----
		public static bool DuplicateShortcutTriggered => Triggered(ShortcutAction.Duplicate);
		public static bool ToggleGridShortcutTriggered => Triggered(ShortcutAction.ToggleGrid);
		public static bool ResetCameraShortcutTriggered => Triggered(ShortcutAction.ResetCamera);
		public static bool UndoShortcutTriggered => Triggered(ShortcutAction.Undo);
		public static bool RedoShortcutTriggered => Triggered(ShortcutAction.Redo) || Triggered(ShortcutAction.RedoAlternative);
		public static bool SelectAllShortcutTriggered => Triggered(ShortcutAction.SelectAll);
		public static bool CopyShortcutTriggered => Triggered(ShortcutAction.Copy);
		public static bool CutShortcutTriggered => Triggered(ShortcutAction.Cut);
		public static bool PasteShortcutTriggered => Triggered(ShortcutAction.Paste);
		public static bool MirrorHorizontalShortcutTriggered => Triggered(ShortcutAction.MirrorHorizontal);
		public static bool MirrorVerticalShortcutTriggered => Triggered(ShortcutAction.MirrorVertical);

		// ---- Single key / simulation shortcuts ----
		// Cancel/confirm/delete remain fixed safety/UI controls.
		public static bool CancelShortcutTriggered => InputHelper.IsKeyDownThisFrame(KeyCode.Escape) || virtualCancelFrame == Time.frameCount;
		static int virtualCancelFrame = -1;

		// Acts as Escape next frame, for an on-screen BACK button where no virtual keyboard
		// input exists (the desktop preview of the touch interface).
		public static void ScheduleCancel() => virtualCancelFrame = Time.frameCount + 1;
		public static bool ConfirmShortcutTriggered => !UI.HasKeyboardFocus && (InputHelper.IsKeyDownThisFrame(KeyCode.Return) || InputHelper.IsKeyDownThisFrame(KeyCode.KeypadEnter));
		public static bool DeleteShortcutTriggered => InputHelper.IsKeyDownThisFrame(KeyCode.Backspace) || InputHelper.IsKeyDownThisFrame(KeyCode.Delete);
		public static bool SimNextStepShortcutTriggered => Triggered(ShortcutAction.SimulationNextStep);
		public static bool SimPauseToggleShortcutTriggered => Triggered(ShortcutAction.SimulationPause);

		// ---- Dev shortcuts ----
		public static bool OpenSaveDataFolderShortcutTriggered => InputHelper.IsKeyDownThisFrame(KeyCode.O) && InputHelper.CtrlIsHeld && InputHelper.ShiftIsHeld && InputHelper.AltIsHeld;

		// ---- Modifiers ----
		public static bool SnapModeHeld => InputHelper.CtrlIsHeld;
		public static bool MultiModeHeld => InputHelper.AltIsHeld || InputHelper.ShiftIsHeld;
		public static bool StraightLineModeHeld => InputHelper.ShiftIsHeld;
		public static bool StraightLineModeTriggered => InputHelper.IsKeyDownThisFrame(KeyCode.LeftShift);
		public static bool CameraActionKeyHeld => InputHelper.AltIsHeld;
		public static bool TakeFirstFromCollectionModifierHeld => InputHelper.CtrlIsHeld || InputHelper.AltIsHeld || InputHelper.ShiftIsHeld;

		public static ShortcutBinding GetBinding(ShortcutAction action)
		{
			AppSettings settings = Main.ActiveAppSettings;
			return settings.GetBinding(action);
		}

		public static string GetBindingDisplayString(ShortcutAction action) => GetBinding(action).ToDisplayString();

		public static string GetActionDisplayName(ShortcutAction action) =>
			action switch
			{
				ShortcutAction.MainMenuNewProject => "New project",
				ShortcutAction.MainMenuOpenProject => "Open project",
				ShortcutAction.MainMenuSettings => "Settings",
				ShortcutAction.MainMenuQuit => "Quit",
				ShortcutAction.Save => "Save",
				ShortcutAction.ChipLibrary => "Chip library",
				ShortcutAction.Preferences => "Project settings",
				ShortcutAction.CreateNewChip => "New chip",
				ShortcutAction.QuitToMainMenu => "Back to the main menu",
				ShortcutAction.Search => "Search",
				ShortcutAction.Duplicate => "Duplicate",
				ShortcutAction.ToggleGrid => "Show or hide the grid",
				ShortcutAction.ResetCamera => "Fit the chip to the screen",
				ShortcutAction.Undo => "Undo",
				ShortcutAction.Redo => "Redo",
				ShortcutAction.SimulationNextStep => "Simulation step",
				ShortcutAction.SimulationPause => "Pause or run the simulation",
				ShortcutAction.MirrorHorizontal => "Mirror horizontally",
				ShortcutAction.MirrorVertical => "Mirror vertically",
				ShortcutAction.SelectAll => "Select all",
				ShortcutAction.Copy => "Copy",
				ShortcutAction.Cut => "Cut",
				ShortcutAction.Paste => "Paste",
				ShortcutAction.RedoAlternative => "Redo (second shortcut)",
				ShortcutAction.CommandPalette => "Search parts and commands",
				ShortcutAction.ShortcutsHelp => "Keyboard shortcuts",
				ShortcutAction.TogglePartsPanel => "Show or hide the parts panel",
				ShortcutAction.ToggleInspector => "Show or hide the details panel",
				_ => action.ToString()
			};

		static bool Triggered(ShortcutAction action)
		{
			ShortcutBinding binding = GetBinding(action);
			if (!binding.IsBound || !InputHelper.IsKeyDownThisFrame(binding.Key)) return false;

			return InputHelper.CtrlIsHeld == binding.Ctrl &&
			       InputHelper.ShiftIsHeld == binding.Shift &&
			       InputHelper.AltIsHeld == binding.Alt;
		}
	}
}

using System;
using DLS.Game;
using DLS.Simulation;
using Seb.Helpers;
using Seb.Vis;
using Seb.Vis.UI;
using UnityEngine;

namespace DLS.Graphics
{
	public static class PortEditMenu
	{
		static SubChipInstance portChip;
		static uint number;

		static readonly UIHandle ID_NumberInput = new("PortChipEdit_Number");
		static readonly Func<string, bool> integerInputValidator = ValidateNumberInput;

		public static void DrawMenu()
		{
			MenuHelper.DrawBackgroundOverlay();
			Draw.ID panelID = UI.ReservePanel();
			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;

			Vector2 pos = UI.Centre + Vector2.up * (UI.HalfHeight * 0.25f);

			using (UI.BeginBoundsScope(true))
			{
				const float panelWidth = 26f;
				Vector2 headerTopLeft = new(pos.x - panelWidth / 2f, pos.y + 3.2f);
				RewiredUI.DrawSectionHeader("PORT SETTINGS", headerTopLeft, panelWidth, true);
				RewiredUI.DrawLabel("TCP port number", pos, true, 0.72f, RewiredUI.SecondaryText, Anchor.TextCentre);

				InputFieldTheme inputFieldTheme = DrawSettings.ActiveUITheme.ChipNameInputField;
				inputFieldTheme.fontSize = DrawSettings.ActiveUITheme.FontSizeRegular;

				Vector2 size = new(8f, DrawSettings.SelectorWheelHeight);
				Vector2 inputPos = UI.PrevBounds.CentreBottom + Vector2.down * DrawSettings.VerticalButtonSpacing;
				InputFieldState state = UI.InputField(ID_NumberInput, inputFieldTheme, inputPos, size, string.Empty, Anchor.CentreTop, 1, integerInputValidator, forceFocus: true);
				bool valid = uint.TryParse(state.text, out number) && PortHub.IsValidPort(number);
				string note = valid ? $"Programs connect to 127.0.0.1:{number}" : $"A number from {PortHub.MinPort} to {PortHub.MaxPort}";
				RewiredUI.DrawLabel(note, UI.PrevBounds.CentreBottom + Vector2.down * 1.1f, false, 0.56f, valid ? RewiredUI.SecondaryText : RewiredUI.Gold, Anchor.TextCentre);


				MenuHelper.CancelConfirmResult result = MenuHelper.DrawCancelConfirmButtons(UI.GetCurrentBoundsScope().BottomLeft, UI.GetCurrentBoundsScope().Width, true, canConfirm: valid);
				MenuHelper.DrawReservedMenuPanel(panelID, UI.GetCurrentBoundsScope());

				if (result == MenuHelper.CancelConfirmResult.Cancel)
				{
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}
				else if (result == MenuHelper.CancelConfirmResult.Confirm)
				{
					Project.ActiveProject.NotifyPortNumberChanged(portChip, number);
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}
			}
		}

		public static void OnMenuOpened()
		{
			portChip = (SubChipInstance)ContextMenu.interactionContext;
			number = portChip.InternalData[0];
			UI.GetInputFieldState(ID_NumberInput).SetText(number.ToString());
		}

		static bool ValidateNumberInput(string s)
		{
			if (s.Length > 5) return false;
			if (string.IsNullOrEmpty(s)) return true;
			if (s.Contains(" ")) return false;
			return int.TryParse(s, out _);
		}
	}
}
using System;
using DLS.Description;
using DLS.Game;
using Seb.Helpers;
using Seb.Types;
using Seb.Vis;
using Seb.Vis.UI;
using UnityEngine;

namespace DLS.Graphics
{
	public static class BottomBarUI
	{
		public const float barHeight = 3;
		const float padY = 0.3f;
		const float buttonSpacing = 0.25f;
		const float buttonHeight = barHeight - padY * 2;
		const string defaultOtherChipsCollectionName = "OTHER";

		static readonly string[] menuButtonNames =
		{
			"NEW CHIP",
			"SAVE CHIP",
			"FIND CHIP",
			"LIBRARY",
			"PREFS",
			"SIM DIAGNOSTICS",
			"EXPORT",
			"SHORTCUTS",
			"MAIN MENU"
		};

		const int NewChipButtonIndex = 0;
		const int SaveChipButtonIndex = 1;
		const int FindChipButtonIndex = 2;
		const int LibraryButtonIndex = 3;
		const int OptionsButtonIndex = 4;
		const int DiagnosticsButtonIndex = 5;
		const int ExportButtonIndex = 6;
		const int ShortcutsButtonIndex = 7;
		const int QuitButtonIndex = 8;

		// ---- State ----
		static float scrollX;
		static float chipBarTotalWidthLastFrame;
		static bool isDraggingChipBar;
		static float mouseDragPrev;
		static bool closeActiveCollectionMultiModeExit;

		static int collectionInteractFrame;
		static ChipCollection activeCollection;
		static Vector2 collectionPopupBottomLeft;
		static Bounds2D barBounds_ScreenSpace;

		// Bottom-bar chip -> collection drag/drop.
		const float chipDragThresholdPixels = 8f;
		static string pendingChipDragName;
		static Vector2 pendingChipDragStartScreen;
		static bool pendingChipDragFromCollectionPopup;
		static bool pendingChipDragFromStandaloneStar;
		static ChipCollection chipDragDropTarget;

		static bool MenuButtonsAndShortcutsEnabled => Project.ActiveProject.CanEditViewedChip;

		// Chip buttons in the bar and its collection popups, sized like the rest of the editor's bars.
		static ButtonTheme ChipTheme
		{
			get
			{
				ButtonTheme theme = DrawSettings.ActiveUITheme.ChipButton;
				theme.fontSize *= 0.78f;
				return theme;
			}
		}

		public static void DrawUI(Project project)
		{
			DrawBottomBar(project);

			if (UIDrawer.ActiveMenu is UIDrawer.MenuType.BottomBarMenuPopup or UIDrawer.MenuType.None)
			{
				HandleKeyboardShortcuts();
			}
		}

		// The menu opened from MENU in the top bar, drawn over everything below it.
		public static void DrawMenuPopup()
		{
			if (UIDrawer.ActiveMenu == UIDrawer.MenuType.BottomBarMenuPopup) DrawPopupMenu();
		}

		static void DrawPopupMenu()
		{
			// Sized like the rest of the top bar.
			ButtonTheme theme = DrawSettings.ActiveUITheme.MenuPopupButtonTheme;
			theme.fontSize *= 0.7f;
			const float textPadX = 0.75f;
			const float columnGap = 2.2f;

			float maxLabelWidth = 0;
			float maxShortcutWidth = 0;
			for (int i = 0; i < menuButtonNames.Length; i++)
			{
				maxLabelWidth = Mathf.Max(maxLabelWidth, Draw.CalculateTextBoundsSize(menuButtonNames[i].AsSpan(), theme.fontSize, theme.font).x);
				string shortcut = GetMenuShortcutText(i);
				if (!string.IsNullOrEmpty(shortcut))
				{
					maxShortcutWidth = Mathf.Max(maxShortcutWidth, Draw.CalculateTextBoundsSize(shortcut.AsSpan(), theme.fontSize, theme.font).x);
				}
			}

			float menuWidth = textPadX * 2 + maxLabelWidth + columnGap + maxShortcutWidth;
			Vector2 pos = new(DesktopToolbar.MenuButtonLeft, UI.Height - DesktopLayout.TopBarHeight - buttonSpacing * 2);
			Vector2 size = new(menuWidth, 2.1f);
			Draw.ID panelID = UI.ReservePanel();

			using (UI.BeginBoundsScope(true))
			{
				for (int i = 0; i < menuButtonNames.Length; i++)
				{
					bool buttonEnabled = MenuButtonsAndShortcutsEnabled || i is QuitButtonIndex or OptionsButtonIndex or DiagnosticsButtonIndex or ExportButtonIndex or ShortcutsButtonIndex;
					bool pressed = UI.Button(
						menuButtonNames[i],
						theme,
						pos,
						size,
						buttonEnabled,
						false,
						false,
						Anchor.TopLeft,
						true,
						textPadX);

					Bounds2D buttonBounds = UI.PrevBounds;
					string shortcut = GetMenuShortcutText(i);
					if (!string.IsNullOrEmpty(shortcut))
					{
						Color shortcutCol = new(0.42f, 0.42f, 0.42f, buttonEnabled ? 1f : 0.45f);
						UI.DrawText(
							shortcut,
							theme.font,
							theme.fontSize,
							buttonBounds.CentreRight + Vector2.left * textPadX,
							Anchor.TextCentreRight,
							shortcutCol);
						UI.OverridePreviousBounds(buttonBounds);
					}

					if (pressed) ButtonPressed(i);
					pos = buttonBounds.BottomLeft;
				}

				// The same frame as the other menus: an accent line along the top.
				Bounds2D uiBounds = UI.GetCurrentBoundsScope();
				Bounds2D panelBounds = Bounds2D.Grow(uiBounds, buttonSpacing * 2);
				UI.ModifyPanel(panelID, panelBounds, RewiredUI.SurfaceRaised);
				RewiredUI.DrawFrame(panelBounds);
			}

			// Close if clicked nothing or pressed esc
			if (UIDrawer.ActiveMenu is UIDrawer.MenuType.BottomBarMenuPopup)
			{
				if (InputHelper.IsAnyMouseButtonDownThisFrame_IgnoreConsumed() && Time.frameCount != DesktopToolbar.MenuToggleFrame)
				{
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}

				if (KeyboardShortcuts.CancelShortcutTriggered)
				{
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.None);
				}
			}

			void ButtonPressed(int i)
			{
				if (i == NewChipButtonIndex) CreateNewChip();
				else if (i == SaveChipButtonIndex) OpenSaveMenu();
				else if (i == FindChipButtonIndex) OpenSearchMenu();
				else if (i == LibraryButtonIndex) OpenLibraryMenu();
				else if (i == OptionsButtonIndex) OpenPreferencesMenu();
				else if (i == DiagnosticsButtonIndex) OpenDiagnosticsMenu();
				else if (i == ExportButtonIndex) ExportMenu.Open(Project.ActiveProject.ActiveDevChipName);
				else if (i == ShortcutsButtonIndex) UIDrawer.SetActiveMenu(UIDrawer.MenuType.ShortcutsHelp);
				else if (i == QuitButtonIndex) ExitToMainMenu();
			}
		}

		static string speedNow = string.Empty;
		static float speedNowTime = -1;

		// At the right end of the bar: whether the simulation runs and how fast. Clicking it opens
		// the preferences, where the speed is set. Returns its left edge.
		static float DrawSimulationStatus(Project project, bool inOtherMenu)
		{
			if (speedNowTime < 0 || Time.unscaledTime - speedNowTime > 0.5f || Time.unscaledTime < speedNowTime)
			{
				speedNow = SimulationSpeed.FormatHz(SimulationSpeed.ClockHz(project.simAvgTicksPerSec, project.stepsPerClockTransition));
				speedNowTime = Time.unscaledTime;
			}

			string target = SimulationSpeed.FormatTarget(project.targetTicksPerSecond, project.stepsPerClockTransition);
			string text = project.simPaused ? "PAUSED" : $"{speedNow} Hz";
			string detail = project.simPaused ? string.Empty : $"of {target}";
			Color col = project.simPaused ? RewiredUI.PausedText : RewiredUI.RunningText;

			const float scale = 0.56f;
			const float detailScale = 0.46f;
			// Room for a few more digits, so the bar does not move with every reading.
			float width = Mathf.Max(13, 3.4f + DesktopTheme.TextWidth(text, scale, true) + (detail.Length > 0 ? 0.7f + DesktopTheme.TextWidth(detail, detailScale) : 0));
			Vector2 topLeft = new(UI.Width - 0.4f - width, barHeight - padY);
			if (DesktopTheme.Button(string.Empty, DesktopTheme.Quiet, topLeft, new Vector2(width, buttonHeight), !inOtherMenu)) OpenPreferencesMenu();
			Bounds2D bounds = UI.PrevBounds;

			UI.DrawCircle(bounds.CentreLeft + Vector2.right * 1.2f, 0.32f, col);
			DesktopTheme.Text(text, bounds.CentreLeft + Vector2.right * 2.2f, scale, Color.white, Anchor.TextCentreLeft, true);
			if (detail.Length > 0) DesktopTheme.Text(detail, bounds.CentreRight + Vector2.left * 0.9f, detailScale, RewiredUI.DimText, Anchor.TextCentreRight);
			UI.OverridePreviousBounds(bounds);
			DesktopTheme.Hint("Clock speed now, of the speed set", Project.ActiveProject == null ? null : KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.Preferences));
			return topLeft.x;
		}

		static string GetMenuShortcutText(int buttonIndex)
		{
			return buttonIndex switch
			{
				NewChipButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.CreateNewChip),
				SaveChipButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.Save),
				FindChipButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.Search),
				LibraryButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.ChipLibrary),
				OptionsButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.Preferences),
				ShortcutsButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.ShortcutsHelp),
				QuitButtonIndex => KeyboardShortcuts.GetBindingDisplayString(ShortcutAction.QuitToMainMenu),
				_ => string.Empty
			};
		}

		static void DrawBottomBar(Project project)
		{
			chipDragDropTarget = null;
			Bounds2D bounds_UISpace = new(Vector2.zero, new Vector2(UI.Width, barHeight));
			barBounds_ScreenSpace = UI.UIToScreenSpace(bounds_UISpace);

			bool inOtherMenu = !(UIDrawer.ActiveMenu is UIDrawer.MenuType.BottomBarMenuPopup or UIDrawer.MenuType.None);
			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;
			// If mouse is over context menu, then ignore inputs (don't want to actually disable the buttons because the grey-out effect is distracting here)
			// Also if middle mouse is held, as may be dragging the bar so don't want to select buttons
			bool ignoreInputs = ContextMenu.HasFocus() || InputHelper.IsMouseHeld(MouseButton.Middle);
			bool isRightClick = InputHelper.IsMouseDownThisFrame(MouseButton.Right);
			if (closeActiveCollectionMultiModeExit && !KeyboardShortcuts.MultiModeHeld)
			{
				closeActiveCollectionMultiModeExit = false;
				activeCollection = null;
			}

			UI.DrawPanel(bounds_UISpace, theme.StarredBarCol);
			UI.DrawLine(bounds_UISpace.TopLeft, bounds_UISpace.TopRight, 0.06f, MobileTheme.LineCol);

			// Starred chips and collections, after a label saying what the bar holds.
			const string label = "STARRED";
			const float labelScale = 0.42f;
			DesktopTheme.Text(label, new Vector2(1f, barHeight / 2), labelScale, RewiredUI.DimText, Anchor.TextCentreLeft, true);
			float chipsLeft = 1f + DesktopTheme.TextWidth(label, labelScale, true) + 0.8f;
			float statusLeft = DrawSimulationStatus(project, inOtherMenu) - buttonSpacing;
			ButtonTheme buttonTheme = ChipTheme;

			using (UI.CreateMaskScopeMinMax(new Vector2(chipsLeft, 0), new Vector2(statusLeft, barHeight)))
			{
				bool chipButtonsEnabled = !inOtherMenu && project.CanEditViewedChip;

				// -- Chip bar drag/scroll input --
				if (MouseIsOverBar())
				{
					const float scrollSensitivity = 2;
					scrollX += Maths.AbsoluteMax(InputHelper.MouseScrollDelta.x, InputHelper.MouseScrollDelta.y) * -scrollSensitivity;
					if (InputHelper.IsMouseDownThisFrame(MouseButton.Middle))
					{
						isDraggingChipBar = true;
						mouseDragPrev = UI.ScreenToUISpace(InputHelper.MousePos).x;
					}
				}

				if (isDraggingChipBar)
				{
					float mouseDragNew = UI.ScreenToUISpace(InputHelper.MousePos).x;
					scrollX += mouseDragNew - mouseDragPrev;
					mouseDragPrev = mouseDragNew;
					if (InputHelper.IsMouseUpThisFrame(MouseButton.Middle))
					{
						isDraggingChipBar = false;
					}
				}

				// -- Draw --
				float chipButtonsRegionStartX = chipsLeft;
				float chipButtonRegionWidth = statusLeft - chipButtonsRegionStartX;

				scrollX = Mathf.Clamp(scrollX, Mathf.Min(0, chipButtonRegionWidth - chipBarTotalWidthLastFrame), 0);
				float buttonPosX = chipButtonsRegionStartX + scrollX;
				float firstButtonLeft = buttonPosX;

				for (int i = 0; i < project.description.StarredList.Count; i++)
				{
					StarredItem starred = project.description.StarredList[i];
					bool isToggledOpenCollection = activeCollection != null && ChipDescription.NameMatch(starred.Name, activeCollection.Name);
					string buttonName = starred.GetDisplayStringForBottomBar(isToggledOpenCollection);

					float textOffsetX = 0;

					Vector2 buttonPos = new(buttonPosX, padY);
					Vector2 buttonSize = new(0.5f, buttonHeight);

					if (starred.IsCollection)
					{
						textOffsetX = -0.2f;
						buttonSize.x += -0.5f;
					}

					bool canAdd = starred.IsCollection || project.ViewedChip.CanAddSubchip(buttonName);

					bool pressed = UI.Button(buttonName, buttonTheme, buttonPos, buttonSize, chipButtonsEnabled && canAdd, true, false, Anchor.BottomLeft, textOffsetX: textOffsetX, ignoreInputs: ignoreInputs);
					Bounds2D starredBounds = UI.PrevBounds;

					if (starred.IsCollection && IsChipCategoryDragActive() && UI.MouseInsideBounds(starredBounds))
					{
						chipDragDropTarget = GetChipCollectionByName(starred.Name);
						DrawDropTargetOutline(starredBounds);
					}

					if (pressed)
					{
						if (starred.IsCollection)
						{
							ChipCollection newActiveCollection = GetChipCollectionByName(starred.Name);
							// Take first item from collection without opening
							if (newActiveCollection.Chips.Count > 0 && KeyboardShortcuts.TakeFirstFromCollectionModifierHeld)
							{
								project.controller.StartPlacing(newActiveCollection.Chips[0]);
								activeCollection = null;
							}
							// Open collection in popup
							else
							{
								collectionPopupBottomLeft = new Vector2(starredBounds.Left, barHeight);
								activeCollection = newActiveCollection == activeCollection ? null : newActiveCollection;
								collectionInteractFrame = Time.frameCount;
								closeActiveCollectionMultiModeExit = false;
							}
						}
						else
						{
							BeginChipCategoryDrag(starred.Name, fromCollectionPopup: false, fromStandaloneStar: true);
						}
					}
					else if (isRightClick && UI.MouseInsideBounds(starredBounds))
					{
						ContextMenu.OpenBottomBarContextMenu(starred.Name, starred.IsCollection, false);
					}


					buttonPosX += UI.PrevBounds.Width + buttonSpacing;
				}

				// Record total width of all buttons to be used as scroll bounds for the next frame
				chipBarTotalWidthLastFrame = UI.PrevBounds.Right - firstButtonLeft + buttonSpacing;
			}


			DrawCollectionsPopup();

			if (IsStandaloneBarDropTarget())
			{
				Bounds2D barBoundsUI = new(Vector2.zero, new Vector2(UI.Width, barHeight));
				DrawDropTargetOutline(barBoundsUI);
			}

			DrawChipCategoryDragGhost();
			FinalizeChipCategoryDrag(project);
		}


		static void DrawCollectionsPopup()
		{
			if (activeCollection == null || activeCollection.Chips.Count <= 0) return;

			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;
			Project project = Project.ActiveProject;

			int firstButtonIndex = activeCollection.Chips.Count - 1;
			int pressedIndex = -1;
			Vector2 layoutOrigin = collectionPopupBottomLeft + new Vector2(0, 0);
			bool expandLeft = layoutOrigin.x > UI.HalfWidth;
			bool isFirstPartial = true;
			bool openedContextMenu = false;

			while (firstButtonIndex >= 0)
			{
				Bounds2D collectionBounds = default;
				int numButtonsToDraw = 0;

				// Layout pass: calculate draw bounds (stop before going past top of screen)
				using (UI.BeginBoundsScope(draw: false))
				{
					Vector2 buttonLayoutPos = layoutOrigin;

					for (int i = firstButtonIndex; i >= 0; i--)
					{
						string chipName = activeCollection.Chips[i];
						UI.Button(chipName, ChipTheme, buttonLayoutPos, new Vector2(0, buttonHeight), false, true, false, Anchor.BottomLeft, false, 0);
						buttonLayoutPos = UI.PrevBounds.TopLeft + Vector2.up * buttonSpacing;

						// Stop if approaching top of screen (we'll draw the rest of the collection starting on a new line)
						if (buttonLayoutPos.y > UI.Height - 0.1f) break;

						collectionBounds = UI.GetCurrentBoundsScope();
						numButtonsToDraw++;
					}
				}

				if (expandLeft && !isFirstPartial)
				{
					collectionBounds = Bounds2D.Translate(collectionBounds, Vector2.left * collectionBounds.Width);
				}

				// Draw the collections (or as much as fit vertically), as well as a background panel
				Bounds2D panelBounds = Bounds2D.Grow(collectionBounds, buttonSpacing * 2);
				panelBounds = new Bounds2D(new Vector2(panelBounds.Min.x, barHeight), panelBounds.Max);
				UI.DrawPanel(panelBounds, theme.StarredBarCol);
				int buttonIndex = DrawCollectionsPopupPartial(collectionBounds.BottomLeft, collectionBounds.Width, firstButtonIndex, numButtonsToDraw, ref openedContextMenu);
				if (buttonIndex != -1) pressedIndex = buttonIndex;

				// Prepare for next part of the collection (if not all did fit on the screen)
				firstButtonIndex -= numButtonsToDraw;
				layoutOrigin = expandLeft ? panelBounds.BottomLeft : panelBounds.BottomRight;
				isFirstPartial = false;
			}

			if (!openedContextMenu)
			{
				if (pressedIndex != -1)
				{
					BeginChipCategoryDrag(activeCollection.Chips[pressedIndex], fromCollectionPopup: true, fromStandaloneStar: false);
				}
				else if (KeyboardShortcuts.CancelShortcutTriggered || (InputHelper.IsAnyMouseButtonDownThisFrame_IgnoreConsumed() && Time.frameCount != collectionInteractFrame && pendingChipDragName == null) || UIDrawer.ActiveMenu != UIDrawer.MenuType.None)
				{
					activeCollection = null;
				}
			}
		}

		static int DrawCollectionsPopupPartial(Vector2 bottomLeftCurr, float maxWidth, int startIndex, int count, ref bool openedContextMenu)
		{
			int pressedIndex = -1;
			int endIndex = startIndex - count + 1;
			ButtonTheme theme = ChipTheme;
			DevChipInstance viewedChip = Project.ActiveProject.ViewedChip;
			bool ignoreInputs = ContextMenu.HasFocus();

			// Draw pop-up buttons
			for (int i = startIndex; i >= endIndex; i--)
			{
				const float offsetX = 0.55f;
				string chipName = activeCollection.Chips[i];
				bool enabled = viewedChip.CanAddSubchip(chipName);
				if (UI.Button(chipName, theme, bottomLeftCurr, new Vector2(maxWidth, buttonHeight), enabled, false, false, Anchor.BottomLeft, true, offsetX, ignoreInputs))
				{
					pressedIndex = i;
				}
				else if (InputHelper.IsMouseDownThisFrame(MouseButton.Right) && UI.MouseInsideBounds(UI.PrevBounds))
				{
					ContextMenu.OpenBottomBarContextMenu(chipName, false, true);
					openedContextMenu = true;
				}

				bottomLeftCurr = UI.PrevBounds.TopLeft + Vector2.up * buttonSpacing;
			}

			return pressedIndex;
		}

		static void BeginChipCategoryDrag(string chipName, bool fromCollectionPopup, bool fromStandaloneStar)
		{
			if (string.IsNullOrWhiteSpace(chipName)) return;

			pendingChipDragName = chipName;
			pendingChipDragStartScreen = InputHelper.MousePos;
			pendingChipDragFromCollectionPopup = fromCollectionPopup;
			pendingChipDragFromStandaloneStar = fromStandaloneStar;
			chipDragDropTarget = null;
		}

		static bool IsChipCategoryDragActive()
		{
			if (pendingChipDragName == null) return false;
			Vector2 delta = InputHelper.MousePos - pendingChipDragStartScreen;
			return delta.sqrMagnitude >= chipDragThresholdPixels * chipDragThresholdPixels;
		}

		static void FinalizeChipCategoryDrag(Project project)
		{
			if (pendingChipDragName == null) return;

			if (KeyboardShortcuts.CancelShortcutTriggered)
			{
				ClearChipCategoryDrag();
				return;
			}

			if (!InputHelper.IsMouseUpThisFrame(MouseButton.Left)) return;

			bool wasDrag = IsChipCategoryDragActive();
			string chipName = pendingChipDragName;
			bool sourceWasPopup = pendingChipDragFromCollectionPopup;
			bool sourceWasStandaloneStar = pendingChipDragFromStandaloneStar;
			ChipCollection target = chipDragDropTarget;

			if (wasDrag)
			{
				if (target != null)
				{
					MoveChipToCollection(project, chipName, target, sourceWasStandaloneStar);
				}
				else if (sourceWasPopup && IsStandaloneBarDropTarget())
				{
					ExtractChipToStandaloneBar(project, chipName);
				}
			}
			else
			{
				project.controller.StartPlacing(project.chipLibrary.GetChipDescription(chipName));

				if (sourceWasPopup && KeyboardShortcuts.MultiModeHeld)
				{
					closeActiveCollectionMultiModeExit = true;
				}
				else
				{
					activeCollection = null;
				}
			}

			ClearChipCategoryDrag();
		}

		static bool IsStandaloneBarDropTarget()
		{
			return pendingChipDragFromCollectionPopup &&
			       IsChipCategoryDragActive() &&
			       chipDragDropTarget == null &&
			       MouseIsOverBar();
		}

		static void ExtractChipToStandaloneBar(Project project, string chipName)
		{
			ChipCollection other = GetOrCreateDefaultCollection(project);
			bool modified = false;

			// A standalone bottom-bar chip still belongs to the library's OTHER
			// collection so the invariant "every chip belongs to a collection"
			// remains intact.
			foreach (ChipCollection collection in project.description.ChipCollections)
			{
				if (collection == other) continue;

				for (int i = collection.Chips.Count - 1; i >= 0; i--)
				{
					if (ChipDescription.NameMatch(collection.Chips[i], chipName))
					{
						collection.Chips.RemoveAt(i);
						modified = true;
					}
				}
			}

			bool inOther = other.Chips.Exists(name => ChipDescription.NameMatch(name, chipName));
			if (!inOther)
			{
				other.Chips.Add(chipName);
				modified = true;
			}

			if (!project.description.IsStarred(chipName, false))
			{
				project.SetStarred(chipName, true, false, autoSave: false);
				modified = true;
			}

			if (modified) project.SaveCurrentProjectDescription();

			activeCollection = null;
			closeActiveCollectionMultiModeExit = false;
		}

		static ChipCollection GetOrCreateDefaultCollection(Project project)
		{
			foreach (ChipCollection collection in project.description.ChipCollections)
			{
				if (ChipDescription.NameMatch(collection.Name, defaultOtherChipsCollectionName))
				{
					return collection;
				}
			}

			ChipCollection created = new(defaultOtherChipsCollectionName);
			project.description.ChipCollections.Add(created);
			return created;
		}

		static void MoveChipToCollection(Project project, string chipName, ChipCollection target, bool removeStandaloneStar)
		{
			bool modified = false;

			foreach (ChipCollection collection in project.description.ChipCollections)
			{
				if (collection == target) continue;

				for (int i = collection.Chips.Count - 1; i >= 0; i--)
				{
					if (ChipDescription.NameMatch(collection.Chips[i], chipName))
					{
						collection.Chips.RemoveAt(i);
						modified = true;
					}
				}
			}

			bool alreadyInTarget = target.Chips.Exists(name => ChipDescription.NameMatch(name, chipName));
			if (!alreadyInTarget)
			{
				target.Chips.Add(chipName);
				modified = true;
			}

			if (removeStandaloneStar && project.description.IsStarred(chipName, false))
			{
				project.SetStarred(chipName, false, false, autoSave: false);
				modified = true;
			}

			if (modified)
			{
				project.SaveCurrentProjectDescription();
			}

			activeCollection = target;
			collectionInteractFrame = Time.frameCount;
			closeActiveCollectionMultiModeExit = false;
		}

		static void DrawDropTargetOutline(Bounds2D bounds)
		{
			Color col = DrawSettings.ActiveUITheme.ChipLibraryCollectionToggleOn.buttonCols.normal;
			const float thickness = 0.09f;
			UI.DrawLine(bounds.BottomLeft, bounds.TopLeft, thickness, col);
			UI.DrawLine(bounds.TopLeft, bounds.TopRight, thickness, col);
			UI.DrawLine(bounds.TopRight, bounds.BottomRight, thickness, col);
			UI.DrawLine(bounds.BottomRight, bounds.BottomLeft, thickness, col);
			UI.OverridePreviousBounds(bounds);
		}

		static void DrawChipCategoryDragGhost()
		{
			if (!IsChipCategoryDragActive()) return;

			DrawSettings.UIThemeDLS theme = DrawSettings.ActiveUITheme;
			string text = chipDragDropTarget != null
				? $"{pendingChipDragName}  ->  {chipDragDropTarget.Name}"
				: IsStandaloneBarDropTarget()
					? $"{pendingChipDragName}  ->  STARRED"
					: pendingChipDragName;

			Vector2 textSize = UI.CalculateTextSize(text, theme.FontSizeRegular * 0.8f, theme.FontBold);
			Vector2 size = textSize + new Vector2(1.6f, 1.0f);
			Vector2 pos = UI.ScreenToUISpace(InputHelper.MousePos) + new Vector2(0.8f, 1.2f);

			UI.DrawPanel(pos, size, theme.MenuPanelCol, Anchor.BottomLeft);
			Bounds2D bounds = UI.PrevBounds;
			UI.DrawText(
				text,
				theme.FontBold,
				theme.FontSizeRegular * 0.8f,
				bounds.CentreLeft + Vector2.right * 0.8f,
				Anchor.TextCentreLeft,
				Color.white);
		}

		static void ClearChipCategoryDrag()
		{
			pendingChipDragName = null;
			pendingChipDragFromCollectionPopup = false;
			pendingChipDragFromStandaloneStar = false;
			chipDragDropTarget = null;
		}

		static ChipCollection GetChipCollectionByName(string name)
		{
			foreach (ChipCollection c in Project.ActiveProject.description.ChipCollections)
			{
				if (ChipDescription.NameMatch(c.Name, name))
				{
					return c;
				}
			}

			throw new Exception("Failed to find collection with name: " + name);
		}

		public static bool MouseIsOverBar() => InputHelper.MouseInBounds_ScreenSpace(barBounds_ScreenSpace);

		public static void ExitToMainMenu()
		{
			if (Project.ActiveProject.ActiveChipHasUnsavedChanges()) UnsavedChangesPopup.OpenPopup(ExitIfTrue);
			else ExitIfTrue(true);

			static void ExitIfTrue(bool exit)
			{
				if (exit)
				{
					Project.ActiveProject.NotifyExit();
					UIDrawer.SetActiveMenu(UIDrawer.MenuType.MainMenu);
				}
			}
		}

		static void OpenSaveMenu() => UIDrawer.SetActiveMenu(UIDrawer.MenuType.ChipSave);
		static void OpenSearchMenu() => UIDrawer.SetActiveMenu(UIDrawer.MenuType.Search);
		static void OpenLibraryMenu() => UIDrawer.SetActiveMenu(UIDrawer.MenuType.ChipLibrary);
		static void OpenPreferencesMenu() => UIDrawer.SetActiveMenu(UIDrawer.MenuType.Preferences);
		static void OpenDiagnosticsMenu() => UIDrawer.SetActiveMenu(UIDrawer.MenuType.SimulationDiagnostics);

		public static void CreateNewChip()
		{
			if (Project.ActiveProject.ActiveChipHasUnsavedChanges()) UnsavedChangesPopup.OpenPopup(ConfirmNewChip);
			else ConfirmNewChip(true);

			static void ConfirmNewChip(bool confirm)
			{
				if (confirm)
				{
					Project.ActiveProject.CreateBlankDevChip();
				}
			}
		}

		static void HandleKeyboardShortcuts()
		{
			if (MenuButtonsAndShortcutsEnabled)
			{
				if (KeyboardShortcuts.CreateNewChipShortcutTriggered) CreateNewChip();
				if (KeyboardShortcuts.SaveShortcutTriggered) OpenSaveMenu();
				if (KeyboardShortcuts.LibraryShortcutTriggered) OpenLibraryMenu();
			}

			if (KeyboardShortcuts.PreferencesShortcutTriggered) OpenPreferencesMenu();
			if (KeyboardShortcuts.QuitToMainMenuShortcutTriggered) ExitToMainMenu();
		}

		public static void Reset()
		{
			scrollX = 0;
			chipBarTotalWidthLastFrame = 0;
			isDraggingChipBar = false;
			activeCollection = null;
			ClearChipCategoryDrag();
		}
	}
}

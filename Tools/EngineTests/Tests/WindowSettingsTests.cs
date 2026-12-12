using DLS.Description;
using NUnit.Framework;
using UnityEngine;

namespace DLS.Tests
{
	public class WindowSettingsTests
	{
		[Test]
		public void WindowThatFitsKeepsItsSize()
		{
			Assert.AreEqual((1280, 720), AppSettings.WindowSizeThatFits(1280, 720, 1920, 1080));
			Assert.AreEqual((2560, 1440), AppSettings.WindowSizeThatFits(2560, 1440, 0, 0), "screen size not known");
		}

		// 2560 x 1440 chosen on a big monitor, then started on a laptop.
		[Test]
		public void WindowBiggerThanTheScreenShrinksKeepingItsShape()
		{
			(int w, int h) = AppSettings.WindowSizeThatFits(2560, 1440, 1366, 768);
			Assert.LessOrEqual(w, 1366);
			Assert.LessOrEqual(h, 768 * 0.9f);
			Assert.AreEqual(16f / 9f, (float)w / h, 0.01f);
		}

		[Test]
		public void BrokenSettingsGetAWindow()
		{
			AppSettings settings = AppSettings.Default();
			settings.ResolutionX = 0;
			settings.ResolutionY = -5;
			settings.fullscreenMode = (FullScreenMode)42;
			settings.Language = 9;
			settings = AppSettings.Normalize(settings);
			Assert.AreEqual(1920, settings.ResolutionX);
			Assert.AreEqual(1080, settings.ResolutionY);
			Assert.AreEqual(FullScreenMode.FullScreenWindow, settings.fullscreenMode);
			Assert.AreEqual(0, settings.Language);
		}
	}
}

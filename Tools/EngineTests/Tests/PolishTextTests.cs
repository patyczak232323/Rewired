using System;
using System.Collections.Generic;
using System.Linq;
using DLS.Game;
using NUnit.Framework;

namespace DLS.Tests
{
	public class PolishTextTests
	{
		static IEnumerable<string> Lines => PolishText.Table.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);

		[Test]
		public void EveryLineIsATextAndItsTranslation()
		{
			foreach (string line in Lines)
			{
				int split = line.IndexOf(" = ", StringComparison.Ordinal);
				Assert.Greater(split, 0, line);
				Assert.Greater(line.Length, split + 3, line);
			}
		}

		// Texts are found whether or not they are in capitals, so one text has one translation.
		[Test]
		public void NoTextIsTranslatedInTwoWays()
		{
			foreach (IGrouping<string, string> same in Lines.GroupBy(line => line.Substring(0, line.IndexOf(" = ", StringComparison.Ordinal)).ToLowerInvariant()))
			{
				Assert.AreEqual(1, same.Select(line => line.Substring(line.IndexOf(" = ", StringComparison.Ordinal))).Distinct().Count(), same.Key);
			}
		}
	}
}

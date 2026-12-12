using System;
using System.Collections.Generic;

namespace ModsCN.Logic;

/// <summary>
/// Replaces English display texts inside a web page: only whole JavaScript string literals
/// ('English' or `English`) and whole element texts (&gt;English&lt;) are touched, so keys,
/// ids and partial words stay as they are.
/// </summary>
public static class HtmlText
{
	public static string Translate(string page, IList<KeyValuePair<string, string>> entries, out int replaced)
	{
		replaced = 0;
		if (string.IsNullOrEmpty(page) || entries == null)
		{
			return page;
		}
		string result = page;
		foreach (KeyValuePair<string, string> entry in entries)
		{
			result = ReplaceWrapped(result, "'", "'", entry.Key, entry.Value, ref replaced);
			result = ReplaceWrapped(result, "`", "`", entry.Key, entry.Value, ref replaced);
			result = ReplaceWrapped(result, ">", "<", entry.Key, entry.Value, ref replaced);
		}
		return result;
	}

	private static string ReplaceWrapped(string text, string open, string close, string english, string chinese, ref int replaced)
	{
		string needle = open + english + close;
		int index = text.IndexOf(needle, StringComparison.Ordinal);
		if (index < 0)
		{
			return text;
		}
		int count = 0;
		while (index >= 0)
		{
			count++;
			index = text.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
		}
		replaced += count;
		return text.Replace(needle, open + chinese + close);
	}
}

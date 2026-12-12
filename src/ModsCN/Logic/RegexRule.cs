using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ModsCN.Logic;

/// <summary>
/// A <c>[regex]</c> table entry: a .NET regular expression over the mod's finished English text and a Chinese
/// replacement with $1, $2 ... references, for texts glued together from pieces whose word order differs in
/// Chinese ("Day " + n -> "第 n 天"). Captured groups are translated by exact lookup when possible (role names...).
/// </summary>
public sealed class RegexRule
{
	public readonly Regex Pattern;

	public readonly string Replacement;

	/// <summary>Plain text the input must contain for the rule to be tried at all (cheap pre-check).</summary>
	public readonly string Hint;

	private RegexRule(Regex pattern, string replacement, string hint)
	{
		Pattern = pattern;
		Replacement = replacement;
		Hint = hint;
	}

	/// <summary>Null and an error message when the pattern does not compile or refers to a missing group.</summary>
	public static RegexRule Compile(string pattern, string replacement, out string error)
	{
		error = null;
		Regex regex;
		try
		{
			regex = new Regex(pattern, RegexOptions.CultureInvariant);
		}
		catch (ArgumentException ex)
		{
			error = "regex does not compile: " + ex.Message;
			return null;
		}
		int groups = regex.GetGroupNumbers().Length - 1;
		foreach (int reference in References(replacement))
		{
			if (reference > groups)
			{
				error = "replacement uses $" + reference + " but the pattern has " + groups + " groups";
				return null;
			}
		}
		return new RegexRule(regex, replacement, LongestPlainRun(pattern));
	}

	/// <summary>The rewritten text, or null when the rule does not match.</summary>
	public string Apply(string input, Func<string, string> translateGroup)
	{
		if (input == null || (Hint.Length > 0 && input.IndexOf(Hint, StringComparison.Ordinal) < 0))
		{
			return null;
		}
		Match match = Pattern.Match(input);
		if (!match.Success)
		{
			return null;
		}
		return Pattern.Replace(input, (Match m) => Expand(m, translateGroup), 1);
	}

	private string Expand(Match match, Func<string, string> translateGroup)
	{
		StringBuilder sb = new StringBuilder(Replacement.Length + 16);
		for (int i = 0; i < Replacement.Length; i++)
		{
			char c = Replacement[i];
			if (c == '$' && i + 1 < Replacement.Length && char.IsDigit(Replacement[i + 1]))
			{
				int j = i + 1;
				while (j < Replacement.Length && char.IsDigit(Replacement[j]))
				{
					j++;
				}
				string value = match.Groups[int.Parse(Replacement.Substring(i + 1, j - i - 1))].Value;
				string translated = (translateGroup != null && value.Length > 0) ? translateGroup(value) : null;
				sb.Append(translated ?? value);
				i = j - 1;
				continue;
			}
			sb.Append(c);
		}
		return sb.ToString();
	}

	public static List<int> References(string replacement)
	{
		List<int> list = new List<int>();
		for (int i = 0; i + 1 < replacement.Length; i++)
		{
			if (replacement[i] != '$' || !char.IsDigit(replacement[i + 1]))
			{
				continue;
			}
			int j = i + 1;
			while (j < replacement.Length && char.IsDigit(replacement[j]))
			{
				j++;
			}
			list.Add(int.Parse(replacement.Substring(i + 1, j - i - 1)));
			i = j - 1;
		}
		return list;
	}

	/// <summary>The longest run of literal letters/digits/spaces/apostrophes in the pattern (outside escapes, classes and group syntax).</summary>
	private static string LongestPlainRun(string pattern)
	{
		string best = "";
		StringBuilder run = new StringBuilder();
		int i = 0;
		while (i < pattern.Length)
		{
			char c = pattern[i];
			bool plain = char.IsLetterOrDigit(c) || c == ' ' || c == '\'';
			if (c == '\\' || c == '[' || c == '(' || c == '{' || !plain)
			{
				// A quantifier after a run applies to its last character only: drop that character.
				if ((c == '?' || c == '*' || c == '+' || c == '{') && run.Length > 0)
				{
					run.Length--;
				}
				if (run.Length > best.Length)
				{
					best = run.ToString();
				}
				run.Length = 0;
				if (c == '\\')
				{
					i += 2;
					continue;
				}
				if (c == '[')
				{
					int close = pattern.IndexOf(']', i + 2);
					i = (close < 0) ? pattern.Length : close + 1;
					continue;
				}
				if (c == '(' && i + 1 < pattern.Length && pattern[i + 1] == '?')
				{
					// (?<name> (?<! (?: ... skip the group syntax up to the first plain character.
					i += 2;
					while (i < pattern.Length && (pattern[i] == '<' || pattern[i] == '!' || pattern[i] == '=' || pattern[i] == ':' || pattern[i] == '>'))
					{
						i++;
					}
					continue;
				}
				if (c == '{')
				{
					int close = pattern.IndexOf('}', i + 1);
					i = (close < 0) ? pattern.Length : close + 1;
					continue;
				}
				i++;
				continue;
			}
			run.Append(c);
			i++;
		}
		if (run.Length > best.Length)
		{
			best = run.ToString();
		}
		return best;
	}
}

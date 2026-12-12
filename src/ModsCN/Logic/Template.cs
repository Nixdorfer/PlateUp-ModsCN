using System;
using System.Collections.Generic;
using System.Text;

namespace ModsCN.Logic;

/// <summary>
/// A text with {0}, {1} ... holes, e.g. "Page {0}" or "{0} GDOs failed to load". Matches a finished
/// string and rebuilds it from a translated template. Literal pieces must separate the holes.
/// </summary>
public sealed class Template
{
	/// <summary>Literal pieces; hole i sits between Pieces[i] and Pieces[i + 1].</summary>
	private readonly string[] _pieces;

	private readonly int[] _holes;

	public int HoleCount => _holes.Length;

	private Template(string[] pieces, int[] holes)
	{
		_pieces = pieces;
		_holes = holes;
	}

	/// <summary>Null when two holes touch (cannot be matched unambiguously).</summary>
	public static Template Compile(string text)
	{
		List<string> pieces = new List<string>();
		List<int> holes = new List<int>();
		StringBuilder sb = new StringBuilder();
		int i = 0;
		while (i < text.Length)
		{
			if (text[i] == '{')
			{
				int j = i + 1;
				while (j < text.Length && char.IsDigit(text[j]))
				{
					j++;
				}
				if (j > i + 1 && j < text.Length && text[j] == '}')
				{
					pieces.Add(sb.ToString());
					sb.Length = 0;
					holes.Add(int.Parse(text.Substring(i + 1, j - i - 1)));
					i = j + 1;
					continue;
				}
			}
			sb.Append(text[i]);
			i++;
		}
		pieces.Add(sb.ToString());
		for (int k = 1; k < pieces.Count - 1; k++)
		{
			if (pieces[k].Length == 0)
			{
				return null;
			}
		}
		return new Template(pieces.ToArray(), holes.ToArray());
	}

	/// <summary>Fills the holes of the template; values are indexed by hole number.</summary>
	public string Fill(Dictionary<int, string> values)
	{
		StringBuilder sb = new StringBuilder(_pieces[0]);
		for (int k = 0; k < _holes.Length; k++)
		{
			sb.Append(values.TryGetValue(_holes[k], out string v) ? v : "");
			sb.Append(_pieces[k + 1]);
		}
		return sb.ToString();
	}

	/// <summary>Matches <paramref name="input"/> against this template; captured hole values go into <paramref name="values"/>.</summary>
	public bool TryMatch(string input, Dictionary<int, string> values)
	{
		values.Clear();
		if (input == null || _holes.Length == 0)
		{
			return false;
		}
		string first = _pieces[0];
		string last = _pieces[_pieces.Length - 1];
		if (input.Length < first.Length + last.Length || !input.StartsWith(first, StringComparison.Ordinal) || !input.EndsWith(last, StringComparison.Ordinal))
		{
			return false;
		}
		int pos = first.Length;
		int end = input.Length - last.Length;
		for (int k = 0; k < _holes.Length; k++)
		{
			int stop;
			if (k == _holes.Length - 1)
			{
				stop = end;
			}
			else
			{
				stop = input.IndexOf(_pieces[k + 1], pos, StringComparison.Ordinal);
				if (stop < 0 || stop > end)
				{
					return false;
				}
			}
			if (stop < pos)
			{
				return false;
			}
			string value = input.Substring(pos, stop - pos);
			if (value.Length == 0)
			{
				return false;
			}
			values[_holes[k]] = value;
			pos = stop + ((k == _holes.Length - 1) ? 0 : _pieces[k + 1].Length);
		}
		return true;
	}
}

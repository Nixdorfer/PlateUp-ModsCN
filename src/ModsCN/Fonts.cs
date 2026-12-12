using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;

namespace ModsCN;

/// <summary>
/// Some mods draw text with fonts that have no Chinese glyphs (e.g. a Segoe UI font asset, or TextMeshPro's
/// default font). While the game is in Chinese a dynamic font asset built from a Chinese system font is added
/// to TextMeshPro's global fallback list, so missing glyphs are drawn instead of shown as boxes.
/// It is only consulted for characters the primary font lacks.
/// <para>
/// TextMeshPro (Unity 2020.3) cannot rasterise a font made by <c>Font.CreateDynamicFontFromOSFont</c>: such a
/// font has no font file behind it. So the font file is located with <c>Font.GetPathsToOSFonts()</c> and loaded
/// with <c>new Font(path)</c> (for .ttc collections the first face is used, which is the regular face for
/// Microsoft YaHei / JhengHei / SimSun). Each candidate is only accepted after it actually produced glyphs for
/// a few Chinese characters; the OS-font-by-name route is the last resort.
/// </para>
/// </summary>
public static class Fonts
{
	/// <summary>Font files, in order of preference (file name, lower case).</summary>
	private static readonly string[] Files = new string[8] { "msyh.ttc", "msyh.ttf", "msjh.ttc", "simhei.ttf", "simsun.ttc", "notosanssc-regular.otf", "notosanscjk-regular.ttc", "pingfang.ttc" };

	private static readonly string[] Names = new string[6] { "Microsoft YaHei UI", "Microsoft YaHei", "Microsoft JhengHei UI", "SimHei", "PingFang SC", "Noto Sans CJK SC" };

	/// <summary>Characters that must render with the fallback before it is used.</summary>
	public const string Probe = "中文设置菜单員";

	public static TMP_FontAsset CjkFallback { get; private set; }

	/// <summary>Where the fallback came from (self-test / log).</summary>
	public static string Source { get; private set; } = "";

	private static bool _failed;

	public static void EnsureCjkFallback()
	{
		if (!Tr.Chinese || _failed)
		{
			return;
		}
		try
		{
			if (CjkFallback == null)
			{
				CjkFallback = Create();
				if (CjkFallback == null)
				{
					_failed = true;
					Tr.LogOnce("no usable Chinese system font found for the text fallback");
					return;
				}
				CjkFallback.name = "ModsCN CJK Fallback";
			}
			List<TMP_FontAsset> list = TMP_Settings.fallbackFontAssets;
			if (list != null)
			{
				if (!list.Contains(CjkFallback))
				{
					list.Add(CjkFallback);
					Tr.LogOnce("Chinese fallback font added to the global fallback list (" + Source + ")");
				}
				return;
			}
			// No global list: add it to every font asset loaded so far.
			int added = 0;
			foreach (TMP_FontAsset asset in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
			{
				if (asset == null || asset == CjkFallback)
				{
					continue;
				}
				if (asset.fallbackFontAssetTable == null)
				{
					asset.fallbackFontAssetTable = new List<TMP_FontAsset>();
				}
				if (!asset.fallbackFontAssetTable.Contains(CjkFallback))
				{
					asset.fallbackFontAssetTable.Add(CjkFallback);
					added++;
				}
			}
			if (added > 0)
			{
				Tr.LogOnce("Chinese fallback font added to " + added + " font assets (" + Source + ")");
			}
		}
		catch (Exception ex)
		{
			_failed = true;
			Tr.LogOnce("Chinese fallback font failed: " + ex.Message);
		}
	}

	private static TMP_FontAsset Create()
	{
		List<string> paths = new List<string>();
		try
		{
			string[] osFonts = Font.GetPathsToOSFonts();
			foreach (string file in Files)
			{
				foreach (string path in osFonts)
				{
					if (string.Equals(Path.GetFileName(path), file, StringComparison.OrdinalIgnoreCase))
					{
						paths.Add(path);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Tr.LogOnce("listing system fonts failed: " + ex.Message);
		}
		foreach (string path in paths)
		{
			TMP_FontAsset asset = TryCreate(() => new Font(path), path);
			if (asset != null)
			{
				return asset;
			}
		}
		return TryCreate(() => Font.CreateDynamicFontFromOSFont(Names, 36), "OS font by name");
	}

	private static TMP_FontAsset TryCreate(Func<Font> make, string source)
	{
		try
		{
			Font font = make();
			if (font == null)
			{
				return null;
			}
			TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(font, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024);
			if (asset == null)
			{
				Tr.LogOnce("font " + source + ": TextMeshPro could not create a font asset");
				return null;
			}
			if (!asset.TryAddCharacters(Probe, out string missing) || !string.IsNullOrEmpty(missing))
			{
				Tr.LogOnce("font " + source + ": no glyphs for \"" + missing + "\", trying the next font");
				UnityEngine.Object.Destroy(asset);
				return null;
			}
			Source = source;
			return asset;
		}
		catch (Exception ex)
		{
			Tr.LogOnce("font " + source + " failed: " + ex.GetType().Name + " " + ex.Message);
			return null;
		}
	}
}

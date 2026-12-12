using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ModsCN;

/// <summary>
/// Some mods draw text with fonts that have no Chinese glyphs (e.g. a Segoe UI font asset, or TextMeshPro's
/// default font). While the game is in Chinese a dynamic font asset built from a Chinese system font is added
/// to TextMeshPro's global fallback list, so missing glyphs are drawn instead of shown as boxes.
/// It is only consulted for characters the primary font lacks.
/// </summary>
public static class Fonts
{
	private static readonly string[] Candidates = new string[6] { "Microsoft YaHei UI", "Microsoft YaHei", "Microsoft JhengHei UI", "SimHei", "PingFang SC", "Noto Sans CJK SC" };

	public static TMP_FontAsset CjkFallback { get; private set; }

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
				Font font = Font.CreateDynamicFontFromOSFont(Candidates, 36);
				if (font == null)
				{
					_failed = true;
					Tr.LogOnce("no Chinese system font found for the text fallback");
					return;
				}
				CjkFallback = TMP_FontAsset.CreateFontAsset(font, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024);
				if (CjkFallback == null)
				{
					_failed = true;
					Tr.LogOnce("could not create the Chinese fallback font asset");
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
					Tr.LogOnce("Chinese fallback font added to the global fallback list (" + CjkFallback.sourceFontFile?.name + ")");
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
				Tr.LogOnce("Chinese fallback font added to " + added + " font assets");
			}
		}
		catch (Exception ex)
		{
			_failed = true;
			Tr.LogOnce("Chinese fallback font failed: " + ex.Message);
		}
	}
}

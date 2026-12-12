using System;
using HarmonyLib;
using KitchenMods;
using ModsCN.Patches;
using UnityEngine;

namespace ModsCN;

/// <summary>
/// Chinese localisation for other PlateUp! mods. Pure display text: nothing here changes how any mod behaves,
/// and with the game in any language other than Chinese every text stays exactly as the mod wrote it.
/// </summary>
public class Main : IModInitializer
{
	public const string MOD_GUID = "nixdorfer.plateup.modscn";

	public const string MOD_NAME = "Mods Chinese Localisation";

	private static bool _applied;

	public void PostActivate(Mod mod)
	{
		if (_applied)
		{
			return;
		}
		_applied = true;
		try
		{
			Tr.Load();
			Harmony harmony = new Harmony(MOD_GUID);
			MenuPatches.Apply(harmony);
			GdoLocaliser.Apply(harmony);
			KeyPatcher.Apply(harmony);
			ParamPatcher.Apply(harmony);
			SinkPatcher.Apply(harmony);
			HtmlPatcher.Apply(harmony);
			LiteralPatcher.Apply(harmony);
			Fonts.EnsureCjkFallback();
			if (KitchenData.GameData.Main != null)
			{
				GdoLocaliser.Inject(KitchenData.GameData.Main, relocaliseNow: true);
			}
			Debug.Log("[ModsCN] ready: " + MenuPatches.Patched + " menu hooks, " + Tr.Literals.Count + " literal texts");
		}
		catch (Exception ex)
		{
			Debug.LogError("[ModsCN] failed to start: " + ex);
		}
		try
		{
			SelfTest.StartIfRequested();
		}
		catch (Exception ex2)
		{
			Debug.LogError("[ModsCN] self-test failed to start: " + ex2);
		}
	}

	public void PreInject()
	{
	}

	public void PostInject()
	{
	}
}

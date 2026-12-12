using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kitchen.Modules;

namespace ModsCN.Patches;

/// <summary>
/// Translates the texts of the game's menu elements. PreferenceSystem, KitchenLib and the mods using them
/// keep their English texts and build the vanilla menus from them every time a menu opens, so this follows
/// language changes on its own and never touches what those mods compare or store.
/// </summary>
internal static class MenuPatches
{
	public static int Patched;

	public static void Apply(Harmony harmony)
	{
		HarmonyMethod text = new HarmonyMethod(typeof(MenuPatches), nameof(TextPrefix));
		HarmonyMethod options = new HarmonyMethod(typeof(MenuPatches), nameof(OptionsPrefix));
		Patch(harmony, typeof(LabelElement), "SetLabel", new Type[1] { typeof(string) }, text);
		Patch(harmony, typeof(ButtonElement), "SetLabel", new Type[1] { typeof(string) }, text);
		Patch(harmony, typeof(SelectElement), "SetLabel", new Type[1] { typeof(string) }, text);
		Patch(harmony, typeof(HeadingElement), "SetHeading", new Type[1] { typeof(string) }, text);
		Patch(harmony, typeof(SelectElement), "SetOptions", new Type[1] { typeof(List<string>) }, options);
	}

	private static void Patch(Harmony harmony, Type type, string name, Type[] args, HarmonyMethod prefix)
	{
		try
		{
			MethodInfo method = AccessTools.Method(type, name, args);
			if (method == null)
			{
				Tr.LogOnce("menu hook missing: " + type.Name + "." + name);
				return;
			}
			harmony.Patch(method, prefix: prefix);
			Patched++;
		}
		catch (Exception ex)
		{
			Tr.LogOnce("menu hook failed: " + type.Name + "." + name + ": " + ex.Message);
		}
	}

	private static void TextPrefix(ref string __0)
	{
		if (__0 != null && __0.Length != 0 && Tr.Chinese)
		{
			__0 = Tr.Menu(__0);
		}
	}

	/// <summary>The option names are copied, never changed in place: the list may belong to the calling mod.</summary>
	private static void OptionsPrefix(ref List<string> __0)
	{
		if (__0 == null || __0.Count == 0 || !Tr.Chinese)
		{
			return;
		}
		List<string> copy = null;
		for (int i = 0; i < __0.Count; i++)
		{
			string translated = Tr.Menu(__0[i]);
			if (!ReferenceEquals(translated, __0[i]) && translated != __0[i])
			{
				if (copy == null)
				{
					copy = new List<string>(__0);
				}
				copy[i] = translated;
			}
		}
		if (copy != null)
		{
			__0 = copy;
		}
	}
}

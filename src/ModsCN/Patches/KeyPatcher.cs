using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ModsCN.Logic;

namespace ModsCN.Patches;

/// <summary>
/// For mods with their own text lookup (e.g. FriendOS: <c>FriendOSLocalization.Text(key, turkish)</c>):
/// a postfix replaces the English result by the Chinese text for that key. If the mod's own language
/// switch picked another language (a true bool argument), its text is kept.
/// </summary>
internal static class KeyPatcher
{
	private static readonly Dictionary<MethodBase, Dictionary<string, string[]>> Maps = new Dictionary<MethodBase, Dictionary<string, string[]>>();

	public static void Apply(Harmony harmony)
	{
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.OfKind("key"))
			{
				int colon = section.Scope.LastIndexOf(':');
				string typeName = section.Scope.Substring(0, Math.Max(0, colon));
				string methodName = section.Scope.Substring(colon + 1);
				Type type = AccessTools.TypeByName(typeName);
				if (type == null)
				{
					mod.Notes.Add("key lookup " + section.Scope + ": type not found (mod missing or updated), skipped");
					continue;
				}
				mod.AssemblyFound = true;
				Dictionary<string, string[]> map = new Dictionary<string, string[]>();
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					map[entry.Key] = new string[2] { entry.Value, Tr.ToHant(entry.Value) };
				}
				foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
				{
					if (method.Name != methodName || method.ReturnType != typeof(string))
					{
						continue;
					}
					ParameterInfo[] parameters = method.GetParameters();
					if (parameters.Length == 0 || parameters[0].ParameterType != typeof(string))
					{
						continue;
					}
					string postfix = (parameters.Length >= 2 && parameters[1].ParameterType == typeof(bool)) ? nameof(PostfixWithFlag) : nameof(Postfix);
					try
					{
						harmony.Patch(method, postfix: new HarmonyMethod(typeof(KeyPatcher), postfix));
						Maps[method] = map;
						mod.KeyMethods++;
					}
					catch (Exception ex)
					{
						mod.Notes.Add("key lookup " + section.Scope + " could not be patched: " + ex.Message);
					}
				}
				if (mod.KeyMethods == 0)
				{
					mod.Notes.Add("key lookup " + section.Scope + ": no matching method");
				}
			}
		}
	}

	private static void Postfix(MethodBase __originalMethod, string __0, ref string __result)
	{
		Apply(__originalMethod, __0, ref __result);
	}

	private static void PostfixWithFlag(MethodBase __originalMethod, string __0, bool __1, ref string __result)
	{
		if (!__1)
		{
			Apply(__originalMethod, __0, ref __result);
		}
	}

	private static void Apply(MethodBase method, string key, ref string result)
	{
		if (key == null || !Tr.Chinese || !Maps.TryGetValue(method, out Dictionary<string, string[]> map) || !map.TryGetValue(key, out string[] value))
		{
			return;
		}
		result = Tr.Traditional ? value[1] : value[0];
	}

	/// <summary>For the self-test: the translated text for a key, or null.</summary>
	public static string Lookup(string typeAndMethod, string key)
	{
		foreach (KeyValuePair<MethodBase, Dictionary<string, string[]>> pair in Maps)
		{
			if ((pair.Key.DeclaringType?.FullName + ":" + pair.Key.Name) == typeAndMethod && pair.Value.TryGetValue(key, out string[] value))
			{
				return value[0];
			}
		}
		return null;
	}
}

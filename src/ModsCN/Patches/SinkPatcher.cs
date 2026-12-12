using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ModsCN.Logic;

namespace ModsCN.Patches;

/// <summary>
/// Three small hooks for texts that do not pass through a UI helper:
/// <list type="bullet">
/// <item><c>[out Namespace.Type:Method=1]</c> — translates a finished message handed back in an out/ref string
/// parameter (e.g. FriendOS <c>TryHire(id, out message)</c>), using the mod's <see cref="ModLookup"/>.</item>
/// <item><c>[result Namespace.Type:Method=Field]</c> — translates a string field of the returned object on the
/// receiving side (e.g. the result text a FriendOS host sends to a guest).</item>
/// <item><c>[suppress Namespace.Type:Method]</c> — while the method runs, every translation is switched off,
/// because the texts it builds are sent to other players and must stay in the mod's own language.</item>
/// </list>
/// Missing types or methods are skipped and noted once (mod absent or updated).
/// </summary>
internal static class SinkPatcher
{
	private static readonly Dictionary<MethodBase, ModLookup> OutMaps = new Dictionary<MethodBase, ModLookup>();

	private static readonly Dictionary<MethodBase, KeyValuePair<FieldInfo, ModLookup>> ResultMaps = new Dictionary<MethodBase, KeyValuePair<FieldInfo, ModLookup>>();

	public static void Apply(Harmony harmony)
	{
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.Sections)
			{
				if (section.Kind != "out" && section.Kind != "result" && section.Kind != "suppress")
				{
					continue;
				}
				foreach (string target in section.Scope.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
				{
					try
					{
						PatchTarget(harmony, mod, section.Kind, target);
					}
					catch (Exception ex)
					{
						mod.Notes.Add("[" + section.Kind + "] " + target + " could not be patched: " + ex.Message);
					}
				}
			}
		}
	}

	private static void PatchTarget(Harmony harmony, ModTable mod, string kind, string target)
	{
		int colon = target.LastIndexOf(':');
		int eq = target.IndexOf('=', Math.Max(colon, 0));
		string typeName = target.Substring(0, Math.Max(colon, 0));
		string methodName = (eq > colon) ? target.Substring(colon + 1, eq - colon - 1) : target.Substring(colon + 1);
		string argument = (eq > colon) ? target.Substring(eq + 1) : "";
		Type type = (colon > 0) ? AccessTools.TypeByName(typeName) : null;
		if (type == null)
		{
			mod.Notes.Add("[" + kind + "] " + target + ": type not found (mod missing or updated), skipped");
			return;
		}
		mod.AssemblyFound = true;
		int patched = 0;
		foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
		{
			if (method.Name != methodName || method.IsAbstract || method.ContainsGenericParameters)
			{
				continue;
			}
			switch (kind)
			{
			case "suppress":
				harmony.Patch(method, prefix: new HarmonyMethod(typeof(SinkPatcher), nameof(SuppressPrefix)), finalizer: new HarmonyMethod(typeof(SinkPatcher), nameof(SuppressFinalizer)));
				patched++;
				break;
			case "out":
			{
				ParameterInfo[] parameters = method.GetParameters();
				if (!int.TryParse(argument, out int index) || index < 0 || index > 3 || index >= parameters.Length || parameters[index].ParameterType != typeof(string).MakeByRefType())
				{
					continue;
				}
				harmony.Patch(method, postfix: new HarmonyMethod(typeof(SinkPatcher), "OutPostfix" + index));
				OutMaps[method] = mod.Lookup;
				patched++;
				break;
			}
			case "result":
			{
				FieldInfo field = (method.ReturnType.IsClass && argument.Length > 0) ? AccessTools.Field(method.ReturnType, argument) : null;
				if (field == null || field.FieldType != typeof(string))
				{
					continue;
				}
				harmony.Patch(method, postfix: new HarmonyMethod(typeof(SinkPatcher), nameof(ResultPostfix)));
				ResultMaps[method] = new KeyValuePair<FieldInfo, ModLookup>(field, mod.Lookup);
				patched++;
				break;
			}
			}
		}
		if (patched == 0)
		{
			mod.Notes.Add("[" + kind + "] " + target + ": no matching method");
		}
		else
		{
			mod.KeyMethods += patched;
		}
	}

	private static void SuppressPrefix()
	{
		Tr.Suppress++;
	}

	private static Exception SuppressFinalizer(Exception __exception)
	{
		if (Tr.Suppress > 0)
		{
			Tr.Suppress--;
		}
		return __exception;
	}

	private static void TranslateOut(MethodBase method, ref string text)
	{
		if (text == null || text.Length == 0 || !Tr.Chinese || !OutMaps.TryGetValue(method, out ModLookup map))
		{
			return;
		}
		string translated = map.Translate(text, Tr.Traditional);
		if (translated != null)
		{
			text = translated;
		}
	}

	private static void OutPostfix0(MethodBase __originalMethod, ref string __0)
	{
		TranslateOut(__originalMethod, ref __0);
	}

	private static void OutPostfix1(MethodBase __originalMethod, ref string __1)
	{
		TranslateOut(__originalMethod, ref __1);
	}

	private static void OutPostfix2(MethodBase __originalMethod, ref string __2)
	{
		TranslateOut(__originalMethod, ref __2);
	}

	private static void OutPostfix3(MethodBase __originalMethod, ref string __3)
	{
		TranslateOut(__originalMethod, ref __3);
	}

	private static void ResultPostfix(MethodBase __originalMethod, object __result)
	{
		try
		{
			if (__result == null || !Tr.Chinese || !ResultMaps.TryGetValue(__originalMethod, out KeyValuePair<FieldInfo, ModLookup> pair))
			{
				return;
			}
			string text = pair.Key.GetValue(__result) as string;
			string translated = pair.Value.Translate(text, Tr.Traditional);
			if (translated != null)
			{
				pair.Key.SetValue(__result, translated);
			}
		}
		catch (Exception ex)
		{
			Tr.LogOnce("result translation failed: " + ex.Message);
		}
	}

	/// <summary>Self-test: runs a text through the lookup of the first [out] hook (null when none).</summary>
	public static string TranslateOutForTest(string text, bool traditional)
	{
		foreach (ModLookup map in OutMaps.Values)
		{
			return map.Translate(text, traditional);
		}
		return null;
	}
}

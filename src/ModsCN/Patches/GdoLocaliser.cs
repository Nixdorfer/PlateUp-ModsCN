using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KitchenData;
using UnityEngine;

namespace ModsCN.Patches;

/// <summary>
/// Game data added by mods (appliances, cards, texts...) usually only has English. KitchenLib then uses
/// the English entry for every language. After the game data is built (and before every re-localisation)
/// this adds a Chinese entry, made from the English one with every listed text translated, and lets the
/// object localise itself again. Chinese entries a mod made itself are left alone.
/// </summary>
internal static class GdoLocaliser
{
	private static readonly HashSet<UnityEngine.Object> OurEntries = new HashSet<UnityEngine.Object>();

	/// <summary>GDO id -> English name of the objects that got a Chinese entry (self-test).</summary>
	public static readonly Dictionary<int, string> Translated = new Dictionary<int, string>();

	/// <summary>"name: text" of game data texts that got no Chinese -> id of their object (self-test).</summary>
	public static readonly Dictionary<string, int> Untranslated = new Dictionary<string, int>();

	/// <summary>Game data objects whose translation threw and was skipped (self-test).</summary>
	public static readonly HashSet<string> Failed = new HashSet<string>();

	public static void Apply(Harmony harmony)
	{
		try
		{
			MethodInfo build = AccessTools.Method(typeof(GameDataConstructor), "BuildGameData", Type.EmptyTypes);
			HarmonyMethod postfix = new HarmonyMethod(typeof(GdoLocaliser), nameof(BuildPostfix))
			{
				priority = Priority.Last
			};
			harmony.Patch(build, postfix: postfix);
			MethodInfo relocalise = AccessTools.Method(typeof(GameData), "ReLocalise");
			harmony.Patch(relocalise, prefix: new HarmonyMethod(typeof(GdoLocaliser), nameof(ReLocalisePrefix)), postfix: new HarmonyMethod(typeof(GdoLocaliser), nameof(ReLocalisePostfix)));
		}
		catch (Exception ex)
		{
			Tr.LogOnce("game-data hooks failed: " + ex);
		}
	}

	private static void BuildPostfix(GameDataConstructor __instance, GameData __result)
	{
		try
		{
			if (__result != null)
			{
				Inject(__result, relocaliseNow: true);
			}
		}
		catch (Exception ex)
		{
			Tr.LogOnce("game-data translation failed: " + ex);
		}
	}

	private static void ReLocalisePrefix(GameData __instance)
	{
		try
		{
			Inject(__instance, relocaliseNow: false);
		}
		catch (Exception ex)
		{
			Tr.LogOnce("game-data translation failed: " + ex);
		}
	}

	private static void ReLocalisePostfix()
	{
		Fonts.EnsureCjkFallback();
	}

	/// <summary>Adds Chinese entries where they are missing. Safe to call repeatedly.</summary>
	public static void Inject(GameData data, bool relocaliseNow)
	{
		if (data?.Objects == null || Tr.GdoHans.Count == 0)
		{
			return;
		}
		foreach (KeyValuePair<int, GameDataObject> pair in data.Objects)
		{
			GameDataObject gdo = pair.Value;
			if (gdo == null)
			{
				continue;
			}
			bool changed = false;
			try
			{
				foreach (object localisationObject in InfoObjects(gdo))
				{
					changed |= InjectInto(gdo, localisationObject, Locale.ChineseSimplified);
					changed |= InjectInto(gdo, localisationObject, Locale.ChineseTraditional);
				}
			}
			catch (Exception ex)
			{
				// One mod's odd Localisation type must not stop the others: skip this object, note it once.
				Failed.Add(gdo.name ?? pair.Key.ToString());
				Tr.LogOnce("translating game data " + gdo.name + " (" + gdo.GetType().Name + ") failed, skipped: " + ex.GetType().Name + " " + ex.Message);
			}
			if (changed && relocaliseNow)
			{
				try
				{
					gdo.Localise(Localisation.CurrentLocale, data.Substitutions);
				}
				catch (Exception ex)
				{
					Tr.LogOnce("re-localising " + gdo.name + " failed: " + ex.Message);
				}
			}
		}
	}

	private static readonly Dictionary<Type, FieldInfo[]> InfoFields = new Dictionary<Type, FieldInfo[]>();

	/// <summary>The LocalisationObject&lt;T&gt; fields of a game data object (Info, ...).</summary>
	private static IEnumerable<object> InfoObjects(GameDataObject gdo)
	{
		Type type = gdo.GetType();
		if (!InfoFields.TryGetValue(type, out FieldInfo[] fields))
		{
			List<FieldInfo> list = new List<FieldInfo>();
			for (Type t = type; t != null && t != typeof(GameDataObject); t = t.BaseType)
			{
				foreach (FieldInfo field in t.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
				{
					if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(LocalisationObject<>))
					{
						list.Add(field);
					}
				}
			}
			fields = list.ToArray();
			InfoFields[type] = fields;
		}
		foreach (FieldInfo field2 in fields)
		{
			object value = field2.GetValue(gdo);
			if (value != null)
			{
				yield return value;
			}
		}
	}

	private static IDictionary Entries(object localisationObject)
	{
		FieldInfo field = AccessTools.Field(localisationObject.GetType(), "Dictionary");
		return field?.GetValue(localisationObject) as IDictionary;
	}

	private static bool InjectInto(GameDataObject gdo, object localisationObject, Locale target)
	{
		IDictionary entries = Entries(localisationObject);
		if (entries == null || !entries.Contains(Locale.English))
		{
			return false;
		}
		Localisation english = entries[Locale.English] as Localisation;
		if (english == null)
		{
			return false;
		}
		Localisation existing = entries.Contains(target) ? (entries[target] as Localisation) : null;
		if (existing != null && (OurEntries.Contains(existing) || !ReferenceEquals(existing, english)))
		{
			// Already done, or the mod ships its own Chinese text.
			return false;
		}
		LocalisationContext context = new LocalisationContext(new List<LocalisationRow>(), null, new List<Locale>());
		Locale sourceLocale = english.Locale;
		english.Export(context);
		int translated = 0;
		int texts = 0;
		foreach (LocalisationRow row in context.Rows)
		{
			string text = row.Get(sourceLocale);
			if (string.IsNullOrEmpty(text))
			{
				continue;
			}
			texts++;
			string chinese = Tr.GdoFor(text, target);
			if (chinese != null)
			{
				row.Set(sourceLocale, chinese);
				translated++;
			}
			else if (target == Locale.ChineseSimplified)
			{
				Untranslated[gdo.name + ": " + text.Replace("\n", " ")] = gdo.ID;
			}
		}
		if (translated == 0)
		{
			return false;
		}
		Localisation clone = (Localisation)ScriptableObject.CreateInstance(english.GetType());
		clone.name = english.name;
		clone.Parent = english.Parent;
		clone.Locale = sourceLocale;
		clone.Import(context);
		clone.Locale = target;
		english.Locale = Locale.English;
		entries[target] = clone;
		OurEntries.Add(clone);
		if (target == Locale.ChineseSimplified)
		{
			Translated[gdo.ID] = gdo.name;
		}
		return true;
	}
}

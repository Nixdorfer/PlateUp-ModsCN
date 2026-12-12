using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ModsCN.Logic;

namespace ModsCN.Patches;

/// <summary>
/// For mods that draw their own UI from hard-coded English strings: every listed display literal in the
/// mod's code is wrapped as <c>Tr.Lit("English", id)</c>, which returns the Chinese text only while the game
/// language is Chinese. Literals that are compared, used as keys or written in constructors are left alone.
/// </summary>
internal static class LiteralPatcher
{
	private sealed class Scope
	{
		public ModTable Mod;

		/// <summary>Type-name prefix ("" = whole assembly).</summary>
		public string TypePrefix;

		public Dictionary<string, int> Ids;
	}

	private static readonly Dictionary<Assembly, List<Scope>> ByAssembly = new Dictionary<Assembly, List<Scope>>();

	private static readonly HashSet<string> Done = new HashSet<string>();

	private static Harmony _harmony;

	private static readonly MethodInfo LitMethod = AccessTools.Method(typeof(Tr), nameof(Tr.Lit));

	/// <summary>Calls whose literal argument must stay as written (comparisons, lookups, replacements).</summary>
	private static readonly HashSet<string> KeepFor = new HashSet<string>
	{
		"op_Equality", "op_Inequality", "Equals", "StartsWith", "EndsWith", "Contains", "IndexOf", "LastIndexOf", "Compare", "CompareOrdinal",
		"Replace", "Split", "TryGetValue", "ContainsKey", "get_Item", "set_Item", "Remove", "Find", "GetComponent", "Parse", "TryParse",
		"Log", "LogWarning", "LogError", "LogInfo", "LogWarn", "LogDebug"
	};

	public static void Apply(Harmony harmony)
	{
		_harmony = harmony;
		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			TryAssembly(assembly);
		}
		AppDomain.CurrentDomain.AssemblyLoad += delegate(object sender, AssemblyLoadEventArgs args)
		{
			TryAssembly(args.LoadedAssembly);
		};
	}

	private static void TryAssembly(Assembly assembly)
	{
		string name;
		try
		{
			name = assembly.GetName().Name;
		}
		catch (Exception)
		{
			return;
		}
		ModTable mod = Tr.ModByAssembly(name);
		if (mod == null)
		{
			return;
		}
		lock (Done)
		{
			if (!Done.Add(name))
			{
				return;
			}
		}
		mod.AssemblyFound = true;
		try
		{
			PatchAssembly(assembly, mod);
		}
		catch (Exception ex)
		{
			Tr.LogOnce("literal patching of " + name + " failed: " + ex);
		}
	}

	private static void PatchAssembly(Assembly assembly, ModTable mod)
	{
		List<Scope> scopes = new List<Scope>();
		foreach (TableSection section in mod.File.OfKind("literal"))
		{
			Scope scope = new Scope
			{
				Mod = mod,
				TypePrefix = section.Scope ?? "",
				Ids = new Dictionary<string, int>()
			};
			foreach (KeyValuePair<string, string> entry in section.Entries)
			{
				scope.Ids[entry.Key] = Tr.AddLiteral(entry.Key, entry.Value);
			}
			scopes.Add(scope);
		}
		if (scopes.Count == 0)
		{
			return;
		}
		lock (ByAssembly)
		{
			ByAssembly[assembly] = scopes;
		}
		Type[] types;
		try
		{
			types = assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException ex)
		{
			types = Array.FindAll(ex.Types, (Type t) => t != null);
			mod.Notes.Add("some types of " + assembly.GetName().Name + " could not be loaded (" + ex.LoaderExceptions.Length + ")");
		}
		Module module = assembly.ManifestModule;
		HarmonyMethod transpiler = new HarmonyMethod(typeof(LiteralPatcher), nameof(Transpiler));
		foreach (Type type in types)
		{
			if (type.ContainsGenericParameters)
			{
				continue;
			}
			string typeName = type.FullName ?? type.Name;
			List<Scope> active = scopes.FindAll((Scope s) => s.TypePrefix.Length == 0 || typeName.StartsWith(s.TypePrefix, StringComparison.Ordinal));
			if (active.Count == 0)
			{
				continue;
			}
			foreach (MethodInfo method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
			{
				if (method.IsAbstract || method.ContainsGenericParameters || !HasListedLiteral(method, module, active))
				{
					continue;
				}
				try
				{
					_harmony.Patch(method, transpiler: transpiler);
					mod.LiteralMethods++;
				}
				catch (Exception ex2)
				{
					mod.Notes.Add("could not patch " + typeName + "." + method.Name + ": " + ex2.GetType().Name + " " + ex2.Message);
				}
			}
		}
		Tr.LogOnce(mod.File.Name + ": " + mod.LiteralSites + " texts in " + mod.LiteralMethods + " methods translated");
	}

	/// <summary>Fast pre-check on the raw IL: does the method load any listed string at all?</summary>
	private static bool HasListedLiteral(MethodInfo method, Module module, List<Scope> scopes)
	{
		byte[] il;
		try
		{
			MethodBody body = method.GetMethodBody();
			if (body == null)
			{
				return false;
			}
			il = body.GetILAsByteArray();
		}
		catch (Exception)
		{
			return false;
		}
		if (il == null)
		{
			return false;
		}
		for (int i = 0; i + 4 < il.Length; i++)
		{
			if (il[i] != 0x72 || il[i + 4] != 0x70)
			{
				continue;
			}
			int token = BitConverter.ToInt32(il, i + 1);
			string value;
			try
			{
				value = module.ResolveString(token);
			}
			catch (Exception)
			{
				continue;
			}
			foreach (Scope scope in scopes)
			{
				if (scope.Ids.ContainsKey(value))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
	{
		List<CodeInstruction> list = new List<CodeInstruction>(instructions);
		List<Scope> scopes = null;
		if (original != null)
		{
			lock (ByAssembly)
			{
				ByAssembly.TryGetValue(original.Module.Assembly, out scopes);
			}
		}
		if (scopes == null)
		{
			return list;
		}
		string typeName = original.DeclaringType?.FullName ?? "";
		List<CodeInstruction> result = new List<CodeInstruction>(list.Count + 8);
		for (int i = 0; i < list.Count; i++)
		{
			CodeInstruction instruction = list[i];
			result.Add(instruction);
			if (instruction.opcode != OpCodes.Ldstr || !(instruction.operand is string text))
			{
				continue;
			}
			int id = -1;
			Scope owner = null;
			foreach (Scope scope in scopes)
			{
				if ((scope.TypePrefix.Length == 0 || typeName.StartsWith(scope.TypePrefix, StringComparison.Ordinal)) && scope.Ids.TryGetValue(text, out id))
				{
					owner = scope;
					break;
				}
			}
			if (owner == null || UsedAsKey(list, i, original))
			{
				continue;
			}
			result.Add(new CodeInstruction(OpCodes.Ldc_I4, id));
			result.Add(new CodeInstruction(OpCodes.Call, LitMethod));
			lock (owner.Mod.LiteralsUsed)
			{
				owner.Mod.LiteralsUsed.Add(text);
				owner.Mod.LiteralSites++;
			}
		}
		return result;
	}

	/// <summary>
	/// True when the string feeds a comparison or lookup within the next instructions. The look-ahead stops at
	/// a store through an out/ref parameter: then the string is no longer the argument of a later call (e.g. the
	/// Debug.Log of the next statement). A static field written outside a static
	/// constructor is a key only when its name does not look like a displayed message.
	/// </summary>
	private static bool UsedAsKey(List<CodeInstruction> list, int index, MethodBase original)
	{
		for (int k = index + 1; k <= index + 3 && k < list.Count; k++)
		{
			CodeInstruction next = list[k];
			if ((next.opcode == OpCodes.Call || next.opcode == OpCodes.Callvirt) && next.operand is MethodBase called)
			{
				return KeepFor.Contains(called.Name);
			}
			if (next.opcode == OpCodes.Stsfld)
			{
				return original is ConstructorInfo || !(next.operand is FieldInfo field) || !LooksLikeMessageField(field.Name);
			}
			if (next.opcode == OpCodes.Ret)
			{
				return false;
			}
			if (IsStore(next.opcode))
			{
				return false;
			}
		}
		return false;
	}

	private static bool IsStore(OpCode opcode)
	{
		string name = opcode.Name;
		// Only stores through out/ref parameters end the look-ahead: a local or instance field may still be
		// compared right after (s = "X"; if (s == y)), so those keep the old behaviour.
		return name.StartsWith("stind", StringComparison.Ordinal) || name.StartsWith("starg", StringComparison.Ordinal);
	}

	private static readonly string[] MessageFieldWords = new string[6] { "message", "error", "status", "notice", "hint", "label" };

	private static bool LooksLikeMessageField(string name)
	{
		string lower = name.ToLowerInvariant();
		for (int i = 0; i < MessageFieldWords.Length; i++)
		{
			if (lower.Contains(MessageFieldWords[i]))
			{
				return true;
			}
		}
		return false;
	}
}

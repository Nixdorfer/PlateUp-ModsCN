using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KitchenData;
using ModsCN.Logic;
using ModsCN.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModsCN;

/// <summary>
/// In-game self-test. Completely inert unless the game is started with --modscn-selftest.
/// Writes one PASS / FAIL / INFO line per check to D:/Proj/PlateUp/_test/ModsCN/result.txt (ending with
/// "SELFTEST DONE") and saves offscreen screenshots of translated menu texts and info cards next to it.
/// Optional: --modscn-selftest-wait=SECONDS (delay after the game data is ready, default 20),
/// --modscn-selftest-quit (quit the game when done).
/// </summary>
public partial class SelfTest : MonoBehaviour
{
	public const string Argument = "--modscn-selftest";

	private const string OutDir = "D:/Proj/PlateUp/_test/ModsCN";

	private readonly List<string> _lines = new List<string>();

	private int _pass;

	private int _fail;

	private static SelfTest _runner;

	private static bool _started;

	private static float _nextTick;

	public static bool Enabled
	{
		get
		{
			try
			{
				return Environment.GetCommandLineArgs().Any((string a) => a == Argument);
			}
			catch (Exception)
			{
				return false;
			}
		}
	}

	private static bool HasArg(string arg)
	{
		return Environment.GetCommandLineArgs().Any((string a) => a == arg);
	}

	private static string ArgValue(string prefix)
	{
		string arg = Environment.GetCommandLineArgs().FirstOrDefault((string a) => a.StartsWith(prefix + "=", StringComparison.Ordinal));
		return arg?.Substring(prefix.Length + 1);
	}

	public static void StartIfRequested()
	{
		if (!Enabled || _started)
		{
			return;
		}
		_started = true;
		// A runner created during mod activation does not survive the boot sequence, so it is created lazily
		// from a render callback once the game is actually ticking.
		Application.onBeforeRender += EnsureRunner;
		Debug.Log("[ModsCN] self-test armed");
	}

	private static void EnsureRunner()
	{
		if (_runner != null || Time.realtimeSinceStartup < _nextTick)
		{
			return;
		}
		_nextTick = Time.realtimeSinceStartup + 1f;
		GameObject gameObject = new GameObject("ModsCNSelfTest");
		DontDestroyOnLoad(gameObject);
		_runner = gameObject.AddComponent<SelfTest>();
	}

	private bool _running;

	private bool _finished;

	private void Start()
	{
		if (!_finished && !_running)
		{
			_running = true;
			StartCoroutine(Run());
		}
	}

	// ---------------------------------------------------------------- result file

	private void Write(string line)
	{
		_lines.Add(line);
		Debug.Log("[MODSCN SELFTEST] " + line);
		try
		{
			Directory.CreateDirectory(OutDir);
			File.WriteAllLines(Path.Combine(OutDir, "result.txt"), _lines.ToArray());
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[MODSCN SELFTEST] cannot write result: " + ex.Message);
		}
	}

	private void Check(string name, bool ok, string detail = "")
	{
		if (ok)
		{
			_pass++;
		}
		else
		{
			_fail++;
		}
		Write((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " — " + detail : ""));
	}

	private void Info(string text)
	{
		Write("INFO " + text);
	}

	private void Step(string name, Action action)
	{
		try
		{
			action();
		}
		catch (Exception ex)
		{
			Check("step '" + name + "' ran without exceptions", ok: false, ex.GetType().Name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "").Split('\n').FirstOrDefault());
		}
	}

	// ---------------------------------------------------------------- run

	private IEnumerator Run()
	{
		Write("ModsCN self-test " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " (Unity " + Application.unityVersion + ")");
		float waitUntil = Time.realtimeSinceStartup + 600f;
		while (GameData.Main == null && Time.realtimeSinceStartup < waitUntil)
		{
			yield return new WaitForSecondsRealtime(1f);
		}
		float delay = 20f;
		if (float.TryParse(ArgValue("--modscn-selftest-wait"), out float parsed))
		{
			delay = parsed;
		}
		yield return new WaitForSecondsRealtime(delay);
		Locale original = Localisation.CurrentLocale;
		Info("game language at start: " + original);
		Step("tables", CheckTables);
		Step("per mod", ReportMods);
		Step("keys", CheckKeys);
		SetLocale(Locale.ChineseSimplified);
		yield return null;
		yield return null;
		Step("menus zh", CheckMenus);
		Step("menu texts in mod code", ScanMenuTexts);
		Step("display hooks", CheckDisplayHooks);
		Step("game data zh", CheckGameData);
		Step("web pages", CheckPages);
		Step("fonts", CheckFonts);
		yield return Capture("menus_zh", MenuSamples());
		yield return Capture("info_cards_zh", CardSamples());
		yield return CaptureRealMenus();
		SetLocale(Locale.ChineseTraditional);
		yield return null;
		Step("traditional", CheckTraditional);
		yield return Capture("menus_zh_tw", MenuSamples());
		SetLocale(Locale.English);
		yield return null;
		Step("english untouched", CheckEnglish);
		SetLocale(original);
		Write("SUMMARY pass=" + _pass + " fail=" + _fail);
		Write("SELFTEST DONE");
		_finished = true;
		if (HasArg("--modscn-selftest-quit"))
		{
			yield return new WaitForSecondsRealtime(1f);
			Application.Quit();
		}
	}

	private static void SetLocale(Locale locale)
	{
		Localisation.CurrentLocale = locale;
		GameData.Main?.ReLocalise(locale);
	}

	// ---------------------------------------------------------------- checks

	private void CheckTables()
	{
		Check("translation tables loaded", Tr.Mods.Count > 0, Tr.Mods.Count + " tables");
		Check("translation tables valid", Tr.LoadProblems.Count == 0, string.Join(" | ", Tr.LoadProblems.Take(10).ToArray()));
		Check("menu element hooks installed", MenuPatches.Patched >= 5, MenuPatches.Patched + " hooks");
		Info("literal texts registered: " + Tr.Literals.Count);
	}

	private void ReportMods()
	{
		foreach (ModTable mod in Tr.Mods)
		{
			TableFile file = mod.File;
			string assembly = file.AssemblyName;
			bool present = assembly.Length == 0 || AppDomain.CurrentDomain.GetAssemblies().Any((Assembly a) => a.GetName().Name == assembly);
			Info(file.Name + " [" + file.Id + "]: " + (present ? "installed" : "NOT installed (skipped)") + ", " + file.EntryCount + " translations, literal sites " + mod.LiteralSites + " in " + mod.LiteralMethods + " methods, hooked text methods " + mod.KeyMethods + ", game data objects " + mod.GdoTranslated);
			if (present)
			{
				List<string> unused = new List<string>();
				foreach (TableSection section in file.OfKind("literal"))
				{
					foreach (KeyValuePair<string, string> entry in section.Entries)
					{
						if (!mod.LiteralsUsed.Contains(entry.Key))
						{
							unused.Add(entry.Key);
						}
					}
				}
				if (unused.Count > 0)
				{
					Info(file.Name + ": " + unused.Count + " literal texts not found in the mod (updated mod or text built elsewhere): " + string.Join(" | ", unused.Take(15).Select(Short).ToArray()));
				}
			}
			foreach (string note in mod.Notes)
			{
				Info(file.Name + ": " + note);
			}
		}
	}

	/// <summary>[key] tables: the Chinese keeps the mod's own placeholders, and the hook returns it.</summary>
	private void CheckKeys()
	{
		SetLocale(Locale.English);
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.OfKind("key"))
			{
				int colon = section.Scope.LastIndexOf(':');
				Type type = HarmonyLib.AccessTools.TypeByName(section.Scope.Substring(0, colon));
				MethodInfo method = type?.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault((MethodInfo m) => m.Name == section.Scope.Substring(colon + 1) && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(string));
				if (method == null)
				{
					Info(mod.File.Name + ": " + section.Scope + " not found, key texts skipped");
					continue;
				}
				int bad = 0;
				int same = 0;
				List<string> problems = new List<string>();
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					object[] args = method.GetParameters().Length == 2 ? new object[2] { entry.Key, false } : new object[1] { entry.Key };
					string english = method.Invoke(null, args) as string ?? "";
					string pa = string.Join(",", TableFile.Placeholders(english).OrderBy((string x) => x).ToArray());
					string pb = string.Join(",", TableFile.Placeholders(entry.Value).OrderBy((string x) => x).ToArray());
					if (pa != pb)
					{
						bad++;
						problems.Add(entry.Key + " (" + pa + " vs " + pb + ")");
					}
					if (english == entry.Key && section.Scope.EndsWith(":Text", StringComparison.Ordinal))
					{
						same++;
					}
				}
				Check(mod.File.Name + " " + section.Scope + ": placeholders match the mod's English", bad == 0, string.Join(" | ", problems.Take(10).ToArray()));
				if (same > 0)
				{
					Info(mod.File.Name + " " + section.Scope + ": " + same + " keys have no English text in this mod version");
				}
				string first = section.Entries.Count > 0 ? section.Entries[0].Key : null;
				if (first != null)
				{
					Localisation.CurrentLocale = Locale.ChineseSimplified;
					object[] args2 = method.GetParameters().Length == 2 ? new object[2] { first, false } : new object[1] { first };
					string chinese = method.Invoke(null, args2) as string;
					Localisation.CurrentLocale = Locale.English;
					Check(mod.File.Name + " " + section.Scope + ": hook returns Chinese", chinese == section.Entries[0].Value, first + " -> " + chinese);
				}
			}
		}
	}

	private void CheckMenus()
	{
		int ok = 0;
		List<string> wrong = new List<string>();
		foreach (ModTable mod in Tr.Mods)
		{
			foreach (TableSection section in mod.File.OfKind("menu"))
			{
				foreach (KeyValuePair<string, string> entry in section.Entries)
				{
					string got = Tr.Menu(entry.Key);
					if (got == entry.Value)
					{
						ok++;
					}
					else
					{
						wrong.Add(entry.Key + " -> " + got);
					}
				}
			}
		}
		Check("menu texts translate", wrong.Count == 0 && ok > 0, ok + " ok; " + string.Join(" | ", wrong.Take(10).ToArray()));
		Check("menu pattern 'Page {0}'", Tr.Menu("Page 3") == "第 3 页", Tr.Menu("Page 3"));
		Check("menu pattern with translated value", Tr.Menu("No Mods preferences.") == "没有 模组 设置。", Tr.Menu("No Mods preferences."));
		Check("unknown menu text stays as is", Tr.Menu("Some Unknown Text 123") == "Some Unknown Text 123");
	}

	private static readonly string[] MenuNamespaces = new string[3] { "PreferenceSystem", "KitchenLib", "Kitchen.Modules" };

	/// <summary>
	/// Finds the texts each installed mod passes to menu builders (PreferenceSystem / KitchenLib / vanilla
	/// AddLabel, AddInfo, AddButton, AddSubmenu, AddOption ...) by reading the mod's code, and lists those the
	/// tables do not translate. Menus are built only when opened, so this covers menus nobody opened in the test.
	/// Ids/keys passed to the same calls are filtered by shape (no space and an underscore/dot, or all lower case).
	/// </summary>
	private void ScanMenuTexts()
	{
		foreach (ModTable mod in Tr.Mods)
		{
			string assemblyName = mod.File.AssemblyName;
			if (assemblyName.Length == 0 || !mod.File.OfKind("menu").Any())
			{
				continue;
			}
			Assembly assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault((Assembly a) => a.GetName().Name == assemblyName);
			if (assembly == null)
			{
				continue;
			}
			HashSet<string> found = new HashSet<string>();
			Type[] types;
			try
			{
				types = assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				types = ex.Types.Where((Type t) => t != null).ToArray();
			}
			foreach (Type type in types)
			{
				foreach (MethodInfo method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
				{
					try
					{
						if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null)
						{
							continue;
						}
					}
					catch (Exception)
					{
						// A method whose body references an assembly that is not installed (e.g. Microsoft.Bcl.HashCode).
						continue;
					}
					List<HarmonyLib.CodeInstruction> code;
					try
					{
						code = HarmonyLib.PatchProcessor.GetOriginalInstructions(method);
					}
					catch (Exception)
					{
						continue;
					}
					List<string> pending = new List<string>();
					foreach (HarmonyLib.CodeInstruction instruction in code)
					{
						if (instruction.opcode == System.Reflection.Emit.OpCodes.Ldstr && instruction.operand is string s)
						{
							pending.Add(s);
							continue;
						}
						if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt || instruction.opcode == System.Reflection.Emit.OpCodes.Newobj) && instruction.operand is MethodBase called)
						{
							string ns = called.DeclaringType?.Namespace ?? "";
							bool menuCall = (called.Name.StartsWith("Add", StringComparison.Ordinal) || called.Name == "SetLabel" || called.Name == "SetHeading") && MenuNamespaces.Any((string n) => ns.StartsWith(n, StringComparison.Ordinal));
							if (menuCall)
							{
								foreach (string text in pending)
								{
									found.Add(text);
								}
							}
							pending.Clear();
						}
					}
				}
			}
			List<string> visible = found.Where(LooksLikeDisplayText).ToList();
			List<string> missing = visible.Where((string t) => Tr.Menu(t) == t).OrderBy((string t) => t, StringComparer.Ordinal).ToList();
			Info(mod.File.Name + ": menu texts found in code " + visible.Count + ", untranslated " + missing.Count + (missing.Count > 0 ? (": " + string.Join(" | ", missing.Take(30).Select(Short).ToArray())) : ""));
		}
	}

	private static bool LooksLikeDisplayText(string text)
	{
		if (string.IsNullOrEmpty(text) || !text.Any(char.IsLetter))
		{
			return false;
		}
		if (text.IndexOf(' ') < 0 && (text.IndexOf('_') >= 0 || text.IndexOf('.') >= 0 || text.IndexOf(':') >= 0 || IsCompoundName(text)))
		{
			return false;
		}
		return !text.All((char c) => !char.IsLetter(c) || char.IsLower(c));
	}

	/// <summary>Texts glued from pieces ([regex]) and texts passed between players ([out]/[result]/[suppress]).</summary>
	private void CheckDisplayHooks()
	{
		ModTable friendOS = Tr.Mods.FirstOrDefault((ModTable m) => m.File.Id == "3833117255");
		if (friendOS == null)
		{
			return;
		}
		ModLookup lookup = friendOS.Lookup;
		Check("regex: 'Day 5' -> '第 5 天'", lookup.Translate("Day 5", traditional: false) == "第 5 天", lookup.Translate("Day 5", traditional: false));
		string hire = lookup.Translate("You have already hired today's Chef candidate.", traditional: false);
		Check("regex: hire message with role translated", hire == "你已经雇用了今天的厨师候选人。", hire);
		string full = lookup.Translate("All staff slots are full for Day 12.", traditional: false);
		Check("regex: full message word order", full == "第 12 天的员工名额已满。", full);
		Check("regex: other text untouched", lookup.Translate("Daylight 5", traditional: false) == null);
		Tr.Suppress++;
		bool suppressed = !Tr.Chinese;
		Tr.Suppress--;
		Check("texts sent to other players stay untranslated while suppressed", suppressed && Tr.Chinese);
		Info("FriendOS display lookup: " + lookup.ExactCount + " exact texts, " + lookup.RuleCount + " regex rules");
	}

	private void CheckGameData()
	{
		Check("modded game data translated", GdoLocaliser.Translated.Count > 0 || !Tr.Mods.Any((ModTable m) => m.File.OfKind("gdo").Any()), GdoLocaliser.Translated.Count + " objects: " + string.Join(", ", GdoLocaliser.Translated.Values.Take(10).ToArray()));
		// Only objects a mod added count; vanilla objects whose Chinese entry is the English one (the game ships
		// a few process names untranslated) are listed separately and are left alone by design.
		HashSet<int> modded = ModdedGdoIds();
		List<string> moddedMissing = GdoLocaliser.Untranslated.Where((KeyValuePair<string, int> p) => modded == null || modded.Contains(p.Value)).Select((KeyValuePair<string, int> p) => p.Key).ToList();
		List<string> vanillaMissing = GdoLocaliser.Untranslated.Where((KeyValuePair<string, int> p) => modded != null && !modded.Contains(p.Value)).Select((KeyValuePair<string, int> p) => p.Key).ToList();
		Info("modded game data objects (KitchenLib registry): " + (modded == null ? "unknown" : modded.Count.ToString()));
		Info("modded game data texts without Chinese (" + moddedMissing.Count + ")" + (moddedMissing.Count > 0 ? ": " + string.Join(" | ", moddedMissing.Take(40).Select(Short).ToArray()) : ""));
		if (vanillaMissing.Count > 0)
		{
			Info("vanilla game data texts the game itself has no Chinese for (not touched, " + vanillaMissing.Count + "): " + string.Join(" | ", vanillaMissing.Take(12).Select(Short).ToArray()));
		}
		if (GdoLocaliser.Failed.Count > 0)
		{
			Info("game data objects skipped after an error (" + GdoLocaliser.Failed.Count + "): " + string.Join(", ", GdoLocaliser.Failed.Take(20).ToArray()));
		}
		foreach (string line in CardSamples())
		{
			Info("info card zh: " + line.Replace("\n", " / "));
		}
	}

	/// <summary>Ids of the game data objects registered through KitchenLib (null when KitchenLib is absent).</summary>
	private static HashSet<int> ModdedGdoIds()
	{
		Type registry = HarmonyLib.AccessTools.TypeByName("KitchenLib.Customs.CustomGDO");
		if (!(HarmonyLib.AccessTools.Field(registry, "GDOs")?.GetValue(null) is System.Collections.IDictionary dictionary))
		{
			return null;
		}
		HashSet<int> ids = new HashSet<int>();
		foreach (object key in dictionary.Keys)
		{
			if (key is int id)
			{
				ids.Add(id);
			}
		}
		return ids;
	}

	private void CheckPages()
	{
		Assembly friendOS = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault((Assembly a) => a.GetName().Name == "FriendOS");
		if (friendOS == null)
		{
			Info("FriendOS not installed; web page check skipped");
			return;
		}
		System.Text.StringBuilder allPages = new System.Text.StringBuilder();
		foreach (string name in friendOS.GetManifestResourceNames().Where((string n) => n.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
		{
			string page;
			using (Stream stream = friendOS.GetManifestResourceStream(name))
			{
				using StreamReader reader = new StreamReader(stream);
				page = reader.ReadToEnd();
			}
			allPages.Append(page);
			string translated = HtmlPatcher.TranslateForTest(page, out int replaced);
			bool scriptsIntact = CountOf(translated, "<script") == CountOf(page, "<script") && CountOf(translated, "'") == CountOf(page, "'") + HtmlPatcher.ExpectedQuoteDelta(page);
			Check("web page " + name + " translated", replaced > 0 && scriptsIntact, replaced + " texts");
		}
		List<string> missingRaw = HtmlPatcher.MissingRawSnippets(allPages.ToString());
		Check("web page code snippets ([htmlraw]) still present", missingRaw.Count == 0, string.Join(" | ", missingRaw.Select(Short).ToArray()));
	}

	private void CheckFonts()
	{
		Fonts.EnsureCjkFallback();
		Check("Chinese font fallback available", Fonts.CjkFallback != null, Fonts.Source);
		TMP_FontAsset font = TMP_Settings.defaultFontAsset;
		if (font != null)
		{
			bool has = font.HasCharacters("设置确定取消员工外卖", out uint[] missing, searchFallbacks: true, tryAddCharacter: true);
			Check("default text font can show Chinese", has, missing == null ? "" : string.Join(",", missing.Select((uint c) => ((char)c).ToString()).ToArray()));
		}
	}

	private void CheckTraditional()
	{
		string accept = Tr.Menu("Accept");
		Check("Traditional Chinese menu text", accept == Tr.ToHant("确定") && accept.Length > 0, accept);
		string settings = Tr.Menu("PreferenceSystem Settings");
		Info("Traditional sample: " + settings + " / " + Tr.Menu("Delete Profile") + " / " + Tr.Menu("Page 2"));
	}

	private void CheckEnglish()
	{
		Check("English menu texts untouched", Tr.Menu("Accept") == "Accept" && Tr.Menu("Page 3") == "Page 3");
		Check("English literal texts untouched", Tr.Literals.Count == 0 || Tr.Lit(Tr.Literals[0][0], 0) == Tr.Literals[0][0]);
	}

	// ---------------------------------------------------------------- samples and screenshots

	private static IEnumerable<string> MenuSamples()
	{
		foreach (ModTable mod in Tr.Mods)
		{
			List<string> texts = new List<string>();
			foreach (TableSection section in mod.File.OfKind("menu"))
			{
				texts.AddRange(section.Entries.Take(6).Select((KeyValuePair<string, string> e) => Tr.Menu(e.Key)));
			}
			if (texts.Count > 0)
			{
				yield return "<b>" + Tr.Menu(mod.File.Name) + "</b>  " + string.Join("  ·  ", texts.ToArray());
			}
		}
		yield return "<b>FriendOS</b>  " + string.Join("  ·  ", new string[5] { "Personnel", "Shop", "Delivery", "BusinessGoal", "HiringOpens" }.Select((string k) => KeyPatcher.Lookup("FriendOS.FriendOSLocalization:Text", k) ?? k).ToArray());
	}

	private static IEnumerable<string> CardSamples()
	{
		GameData data = GameData.Main;
		if (data == null)
		{
			yield break;
		}
		foreach (int id in GdoLocaliser.Translated.Keys.Take(6))
		{
			GameDataObject gdo = data.Get<GameDataObject>(id);
			if (gdo == null)
			{
				continue;
			}
			string name = FieldText(gdo, "Name");
			string description = FieldText(gdo, "Description");
			yield return "<b>" + (name ?? gdo.name) + "</b>\n" + (description ?? "");
		}
	}

	private static string FieldText(object target, string field)
	{
		FieldInfo info = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		return info?.GetValue(target) as string;
	}

	private IEnumerator Capture(string name, IEnumerable<string> lines)
	{
		List<string> list = null;
		Step("collect " + name, delegate
		{
			list = lines.ToList();
		});
		if (list == null || list.Count == 0)
		{
			Info("nothing to draw for " + name);
			yield break;
		}
		GameObject root = null;
		Step("build " + name, delegate
		{
			root = new GameObject("ModsCN SelfTest Canvas");
			Canvas canvas = root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			CanvasScaler scaler = root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920f, 1080f);
			GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
			panel.transform.SetParent(root.transform, worldPositionStays: false);
			panel.GetComponent<Image>().color = new Color(0.12f, 0.14f, 0.18f, 1f);
			RectTransform panelRect = panel.GetComponent<RectTransform>();
			panelRect.anchorMin = Vector2.zero;
			panelRect.anchorMax = Vector2.one;
			panelRect.offsetMin = Vector2.zero;
			panelRect.offsetMax = Vector2.zero;
			float y = -30f;
			foreach (string line in list)
			{
				GameObject text = new GameObject("Line", typeof(RectTransform), typeof(TextMeshProUGUI));
				text.transform.SetParent(panel.transform, worldPositionStays: false);
				TextMeshProUGUI tmp = text.GetComponent<TextMeshProUGUI>();
				if (TMP_Settings.defaultFontAsset != null)
				{
					tmp.font = TMP_Settings.defaultFontAsset;
				}
				tmp.fontSize = 24f;
				tmp.color = Color.white;
				tmp.enableWordWrapping = true;
				tmp.text = line;
				RectTransform rect = text.GetComponent<RectTransform>();
				rect.anchorMin = new Vector2(0f, 1f);
				rect.anchorMax = new Vector2(1f, 1f);
				rect.pivot = new Vector2(0f, 1f);
				rect.offsetMin = new Vector2(40f, y - 120f);
				rect.offsetMax = new Vector2(-40f, y);
				y -= 130f;
			}
		});
		yield return null;
		Step("capture " + name, delegate
		{
			Canvas canvas = root.GetComponent<Canvas>();
			int width = 1920;
			int height = 1080;
			RenderTexture rt = new RenderTexture(width, height, 24);
			GameObject cameraObject = new GameObject("ModsCN SelfTest Camera");
			cameraObject.transform.position = new Vector3(0f, -5000f, 0f);
			Camera camera = cameraObject.AddComponent<Camera>();
			camera.orthographic = true;
			camera.clearFlags = CameraClearFlags.SolidColor;
			camera.backgroundColor = Color.black;
			camera.cullingMask = 32;
			camera.targetTexture = rt;
			SetLayer(root.transform, 5);
			canvas.renderMode = RenderMode.ScreenSpaceCamera;
			canvas.worldCamera = camera;
			canvas.planeDistance = 1f;
			try
			{
				Canvas.ForceUpdateCanvases();
				camera.Render();
				RenderTexture.active = rt;
				Texture2D texture = new Texture2D(width, height, TextureFormat.RGB24, mipChain: false);
				texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
				texture.Apply();
				RenderTexture.active = null;
				Directory.CreateDirectory(OutDir);
				File.WriteAllBytes(Path.Combine(OutDir, name + ".png"), texture.EncodeToPNG());
				Color32[] pixels = texture.GetPixels32();
				int distinct = pixels.Where((Color32 p, int i) => i % 997 == 0).Select((Color32 p) => (p.r << 16) | (p.g << 8) | p.b).Distinct().Count();
				Check("screenshot " + name + ".png", distinct > 2, "distinct colours " + distinct);
				Destroy(texture);
			}
			finally
			{
				camera.targetTexture = null;
				Destroy(cameraObject);
				rt.Release();
				Destroy(rt);
				Destroy(root);
			}
		});
		yield return null;
	}

	private static void SetLayer(Transform transform, int layer)
	{
		transform.gameObject.layer = layer;
		foreach (Transform child in transform)
		{
			SetLayer(child, layer);
		}
	}

	private static int CountOf(string text, string part)
	{
		int count = 0;
		int index = 0;
		while ((index = text.IndexOf(part, index, StringComparison.Ordinal)) >= 0)
		{
			count++;
			index += part.Length;
		}
		return count;
	}

	private static string Short(string text)
	{
		text = text.Replace("\n", " ");
		return text.Length > 60 ? text.Substring(0, 57) + "..." : text;
	}
}

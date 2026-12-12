using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kitchen;
using Kitchen.Modules;
using TMPro;
using UnityEngine;

namespace ModsCN;

/// <summary>
/// Self-test part that opens the REAL title-screen menus (vanilla start/options menu plus every menu a mod
/// registered through PreferenceSystem / KitchenLib), reads the texts the game actually shows and renders
/// each menu offscreen to realmenu_*.png. Runs on the title screen, before any save is touched.
/// </summary>
public partial class SelfTest
{
	private const int MaxRealMenuShots = 20;

	private IEnumerator CaptureRealMenus()
	{
		MainMenuView view = null;
		float until = Time.realtimeSinceStartup + 60f;
		while ((view = FindObjectOfType<MainMenuView>()) == null && Time.realtimeSinceStartup < until)
		{
			yield return new WaitForSecondsRealtime(1f);
		}
		if (view == null)
		{
			Info("title-screen menu not found; real menu screenshots skipped");
			yield break;
		}
		Dictionary<Type, Menu<MenuAction>> menus = null;
		Tr.SeenMenuTexts = new Dictionary<string, bool>();
		Step("open the real main menu", delegate
		{
			// What a key press on the splash screen does (MainMenuView.TakeInput / OpenMultiplayerMenu).
			(AccessTools.Field(typeof(MainMenuView), "SplashScreen")?.GetValue(view) as GameObject)?.SetActive(value: false);
			FieldInfo state = AccessTools.Field(typeof(MainMenuView), "State");
			state.SetValue(view, Enum.Parse(state.FieldType, "Menu"));
			AccessTools.Method(typeof(LocalMenuView<MenuAction>), "CreateForPlayer").Invoke(view, new object[1] { -1 });
			menus = AccessTools.Field(typeof(LocalMenuView<MenuAction>), "Menus").GetValue(view) as Dictionary<Type, Menu<MenuAction>>;
		});
		if (menus == null)
		{
			yield break;
		}
		yield return new WaitForSecondsRealtime(1f);
		List<Type> targets = new List<Type> { typeof(StartMainMenu), typeof(OptionsMenu<MenuAction>) };
		targets.AddRange(menus.Where((KeyValuePair<Type, Menu<MenuAction>> p) => p.Value != null && IsModMenu(p.Key, p.Value)).Select((KeyValuePair<Type, Menu<MenuAction>> p) => p.Key).OrderBy((Type t) => t.FullName, StringComparer.Ordinal));
		Info("title-screen menus: " + menus.Count + " registered, " + (targets.Count - 2) + " from mods: " + string.Join(", ", targets.Skip(2).Select(MenuName).ToArray()));
		Check("mod menus registered on the title screen (PreferenceSystem / KitchenLib)", targets.Count > 2, (targets.Count - 2) + " menus");
		MethodInfo setMenu = AccessTools.Method(typeof(LocalMenuView<MenuAction>), "SetMenu");
		int shots = 0;
		int chineseMenus = 0;
		int opened = 0;
		HashSet<string> untranslated = new HashSet<string>();
		FieldInfo transition = AccessTools.Field(typeof(MainMenuView), "TransitionToMenu");
		foreach (Type type in targets)
		{
			string name = MenuName(type);
			if (ConditionalMenus.Contains(type.FullName))
			{
				// KitchenLib opens these only when something failed to load; their Setup throws otherwise.
				Info("real menu " + name + " skipped (only shown by KitchenLib after a load failure)");
				continue;
			}
			if (type.FullName == "KitchenLib.UI.PlateUp.ModAchievementsMenu" && !AnyModAchievements())
			{
				// Its Setup indexes the first achievements manager; KitchenLib hides the button when there is none.
				Info("real menu " + name + " skipped (no installed mod has achievements)");
				continue;
			}
			bool ok = true;
			try
			{
				setMenu.Invoke(view, new object[3] { type, false, false });
			}
			catch (Exception ex)
			{
				Exception inner = ex.InnerException ?? ex;
				ok = false;
				string where = (inner.StackTrace ?? "").Split('\n').FirstOrDefault() ?? "";
				// Our own hooks must never break a menu; a mod menu that needs a running game is only noted.
				if ((inner.StackTrace ?? "").Contains("ModsCN"))
				{
					Check("real menu " + name + " opens", ok: false, inner.GetType().Name + ": " + inner.Message + " @ " + where);
				}
				else
				{
					Info("real menu " + name + " cannot be opened on the title screen: " + inner.GetType().Name + ": " + inner.Message);
				}
			}
			if (!ok)
			{
				continue;
			}
			// MainMenuView switches menus after a short transition animation (PerformSetMenuPostTransition).
			yield return new WaitForSecondsRealtime(1.2f);
			if (transition != null && transition.GetValue(view) != null)
			{
				// The menu's own Setup threw inside the transition (the game logs it); unblock the view.
				transition.SetValue(view, null);
				Info("real menu " + name + " could not be built on the title screen (the mod's Setup failed, see Player.log)");
				continue;
			}
			opened++;
			List<string> texts = new List<string>();
			Step("read texts of " + name, delegate
			{
				foreach (TMP_Text text in view.ButtonContainer.GetComponentsInChildren<TMP_Text>())
				{
					string value = text.text;
					if (!string.IsNullOrEmpty(value) && !texts.Contains(value))
					{
						texts.Add(value);
					}
				}
			});
			List<string> english = texts.Where(IsUntranslatedEnglish).ToList();
			foreach (string text2 in english)
			{
				untranslated.Add(text2);
			}
			bool chinese = texts.Any(HasCjk);
			if (chinese)
			{
				chineseMenus++;
			}
			Info("real menu " + name + ": " + texts.Count + " texts: " + string.Join(" | ", texts.Take(14).Select(Short).ToArray()) + (english.Count > 0 ? "  [English left: " + string.Join(" | ", english.Select(Short).ToArray()) + "]" : ""));
			if (shots < MaxRealMenuShots)
			{
				shots++;
				string file = "realmenu_" + shots.ToString("00") + "_" + SafeFileName(name);
				Step("capture " + file, delegate
				{
					CaptureCamera(file);
				});
			}
		}
		Check("real menus opened", opened >= 2, opened + " of " + targets.Count);
		Check("real menus show Chinese text", chineseMenus == opened && opened > 0, chineseMenus + " of " + opened);
		Info("English texts left in real menus (" + untranslated.Count + "): " + string.Join(" | ", untranslated.OrderBy((string t) => t, StringComparer.Ordinal).Select(Short).ToArray()));
		List<string> seenMissing = Tr.SeenMenuTexts.Where((KeyValuePair<string, bool> p) => !p.Value && IsUntranslatedEnglish(p.Key)).Select((KeyValuePair<string, bool> p) => p.Key).OrderBy((string t) => t, StringComparer.Ordinal).ToList();
		Info("menu element texts passed through the hooks: " + Tr.SeenMenuTexts.Count + ", English without translation " + seenMissing.Count + (seenMissing.Count > 0 ? ": " + string.Join(" | ", seenMissing.Take(40).Select(Short).ToArray()) : ""));
		Tr.SeenMenuTexts = null;
		Step("back to the start menu", delegate
		{
			setMenu.Invoke(view, new object[3] { typeof(StartMainMenu), false, false });
		});
		yield return null;
	}

	private static readonly HashSet<string> ConditionalMenus = new HashSet<string> { "KitchenLib.UI.PlateUp.FailedGDOsMenu", "KitchenLib.UI.PlateUp.FailedModsMenu" };

	private static readonly System.Text.RegularExpressions.Regex Tags = new System.Text.RegularExpressions.Regex("<[^>]*>");

	private static readonly System.Text.RegularExpressions.Regex ModVersion = new System.Text.RegularExpressions.Regex("^\\S.*\\s+v\\d+(\\.\\d+)*$");

	private static bool AnyModAchievements()
	{
		Type manager = AccessTools.TypeByName("KitchenLib.Achievements.AchievementsManager");
		object managers = manager == null ? null : (AccessTools.Field(manager, "Managers")?.GetValue(null) ?? AccessTools.Property(manager, "Managers")?.GetValue(null));
		return managers is System.Collections.ICollection collection && collection.Count > 0;
	}

	private static bool IsModMenu(Type key, object menu)
	{
		return !IsVanilla(key.Assembly) || !IsVanilla(menu.GetType().Assembly);
	}

	private static bool IsVanilla(Assembly assembly)
	{
		string name = assembly.GetName().Name;
		return name.StartsWith("Kitchen.", StringComparison.Ordinal) || name == "KitchenMode" || name.StartsWith("Unity", StringComparison.Ordinal);
	}

	private static string MenuName(Type type)
	{
		string name = type.Name;
		int tick = name.IndexOf('`');
		if (tick > 0)
		{
			name = name.Substring(0, tick);
		}
		string ns = type.Namespace ?? type.Assembly.GetName().Name;
		return ns + "." + name;
	}

	private static string SafeFileName(string text)
	{
		char[] chars = text.Select((char c) => char.IsLetterOrDigit(c) ? c : '_').ToArray();
		string result = new string(chars);
		return result.Length > 60 ? result.Substring(result.Length - 60) : result;
	}

	private static bool HasCjk(string text)
	{
		return text.Any((char c) => c >= '一' && c <= '鿿');
	}

	/// <summary>
	/// A text with an English word (two letters or more) and no Chinese at all. Rich-text tags, mod names with
	/// their version ("FriendOS     v0.1.0", KitchenLib's mod list) and single compound names ("PreferenceSystem")
	/// are names, not text to translate.
	/// </summary>
	private static bool IsUntranslatedEnglish(string text)
	{
		if (string.IsNullOrEmpty(text) || HasCjk(text))
		{
			return false;
		}
		text = Tags.Replace(text, "").Trim();
		if (ModVersion.IsMatch(text) || IsCompoundName(text))
		{
			return false;
		}
		int run = 0;
		foreach (char c in text)
		{
			run = (c < '\u0080' && char.IsLetter(c)) ? run + 1 : 0;
			if (run >= 2)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>One word without spaces with an upper-case letter after a lower-case one (ids and product names).</summary>
	internal static bool IsCompoundName(string text)
	{
		if (text.Length == 0 || text.IndexOf(' ') >= 0)
		{
			return false;
		}
		for (int i = 1; i < text.Length; i++)
		{
			if (char.IsUpper(text[i]) && char.IsLower(text[i - 1]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>Renders the main camera into a texture (ScreenCapture is black under RDP) and saves it.</summary>
	private void CaptureCamera(string name)
	{
		Camera camera = Camera.main ?? Camera.allCameras.OrderByDescending((Camera c) => c.depth).FirstOrDefault();
		if (camera == null)
		{
			Info("no camera for " + name);
			return;
		}
		int width = 1280;
		int height = 720;
		RenderTexture rt = new RenderTexture(width, height, 24);
		RenderTexture previous = camera.targetTexture;
		Texture2D texture = new Texture2D(width, height, TextureFormat.RGB24, mipChain: false);
		try
		{
			camera.targetTexture = rt;
			camera.Render();
			RenderTexture.active = rt;
			texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
			texture.Apply();
			RenderTexture.active = null;
			Directory.CreateDirectory(OutDir);
			File.WriteAllBytes(Path.Combine(OutDir, name + ".png"), texture.EncodeToPNG());
			Color32[] pixels = texture.GetPixels32();
			int distinct = pixels.Where((Color32 p, int i) => i % 997 == 0).Select((Color32 p) => (p.r << 16) | (p.g << 8) | p.b).Distinct().Count();
			Check("screenshot " + name + ".png", distinct > 2, "camera " + camera.name + ", distinct colours " + distinct);
		}
		finally
		{
			camera.targetTexture = previous;
			RenderTexture.active = null;
			rt.Release();
			Destroy(rt);
			Destroy(texture);
		}
	}
}

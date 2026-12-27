using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CampTime;

/// Adds "F7 Camp settings" to the game's own prompts while a camp is being placed or is running.
/// It is a copy of one of the game's rows, so the originals are never touched.
[HarmonyPatch]
internal static class Hint
{
    private const string Text = "Camp settings";

    private static GameObject _row;
    private static FunTextTMP _label;
    private static TMPro.TextMeshProUGUI _key;
    private static bool _failed;

    // While a camp is being placed the game calls this every frame.
    [HarmonyPatch(typeof(PromptUI), nameof(PromptUI.ShowPrompt))]
    [HarmonyPostfix]
    private static void AfterShowPrompt(PromptUI __instance, MonoBehaviour monoBehaviour)
    {
        if (_failed) return;
        try
        {
            bool show = Plugin.GameHint.Value && Wanted(monoBehaviour);
            if (show && _row == null) Create(__instance);
            if (_row != null && _row.activeSelf != show) _row.SetActive(show);
        }
        catch (Exception e)
        {
            Fail(e.ToString());
        }
    }

    /// Called every frame. The copied label still listens for its original, translated text.
    internal static void Tick()
    {
        if (_failed || _row == null || !_row.activeInHierarchy) return;
        try
        {
            if (_label.text != Text) _label.text = Text;
            string key = Plugin.PanelKey.Value.ToString();
            if (_key.text != key) _key.text = key;
        }
        catch (Exception e)
        {
            Fail(e.ToString());
        }
    }

    private static bool Wanted(MonoBehaviour owner)
    {
        // CampToolUI while placing, CancelCampUI while camping. Cabins aren't affected by the mod.
        if (owner == null || Shared.Current == null || !owner.gameObject.name.Contains("Camp")) return false;
        return CampManager.Instance == null || !CampManager.Instance.IsCampingAtCabin;
    }

    private static void Create(PromptUI prompts)
    {
        var icons = prompts.inputActionIcons;
        if (icons == null || icons.Count == 0) throw new InvalidOperationException("the game has no prompts to copy");
        var original = icons[0].transform.parent;
        if (original.parent.GetComponent<LayoutGroup>() == null) throw new InvalidOperationException("the prompts are not in a layout group");

        var row = UnityEngine.Object.Instantiate(original.gameObject, original.parent);
        try
        {
            row.name = "CampTimeHint";
            row.transform.SetAsLastSibling();
            var icon = row.GetComponentInChildren<UIInputActionIcon>(true);
            foreach (var text in row.GetComponentsInChildren<FunTextTMP>(true))
                if (!text.transform.IsChildOf(icon.transform)) _label = text;
            if (_label == null) throw new InvalidOperationException("the prompt has no label");

            var elements = icon.Elements;
            for (int i = 1; i < elements.Length; i++) elements[i].gameObject.SetActive(false);
            var element = elements[0];
            element.gameObject.SetActive(true);
            if (element.HoldPanel != null) element.HoldPanel.gameObject.SetActive(false);
            if (element.SeparatorText != null) element.SeparatorText.gameObject.SetActive(false);
            element.IconImage.sprite = icon.inputIcons.PC.DefaultKey;
            element.IconImage.gameObject.SetActive(true);
            element.IconImage.enabled = true;
            _key = element.IconText;
            _key.gameObject.SetActive(true);
            _key.enabled = true;
            // It would turn the icon back into the game's action when the controls change.
            UnityEngine.Object.Destroy(icon);
            _row = row;
            Tick();
            Plugin.Logger.LogInfo("Added the hint to the game's camp prompts");
        }
        catch
        {
            UnityEngine.Object.Destroy(row);
            throw;
        }
    }

    private static void Fail(string reason)
    {
        _failed = true;
        if (_row != null) UnityEngine.Object.Destroy(_row);
        Plugin.Logger.LogWarning($"Couldn't add the hint to the game's prompts, so there is none. The rest of the mod still works.\n{reason}");
    }
}

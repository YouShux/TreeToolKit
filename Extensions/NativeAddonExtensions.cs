using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Primitives;
using KamiToolKit.UI.Nodes.Components;
using OmenTools.Extensions;

namespace TreeToolKit;

public static unsafe class NativeAddonExtensions
{
    /// <summary>清空并隐藏窗口标题栏文字与分隔线，用于满足 KamiToolKit 非空 Title 校验的无标题原生窗口。</summary>
    public static void HideTitleHeader(this WindowNode window)
    {
        window.SetTitle(string.Empty, string.Empty);
        window.TitleNode.IsVisible        = false;
        window.SubtitleNode.IsVisible     = false;
        window.DividingLineNode.IsVisible = false;
    }

    /// <summary>打开窗口；已打开时将其置于前台。必须在游戏主线程调用。</summary>
    public static void OpenOrFocus(this NativeAddon window)
    {
        ThreadSafety.AssertMainThread();
        if (!window.IsOpen)
        {
            window.Open();
            return;
        }

        AtkUnitBase* addon = window;
        addon->Focus();
    }

    /// <summary>
    /// 判断原生界面当前是否处于会被游戏实际绘制的状态。
    /// 遵循原生 <c>AtkUnitManager::Draw</c> 的渲染门禁（含“隐藏详细信息”写入的 <see cref="AtkUnitBase.VisibilityFlags"/> 与隐藏 UI 模式）。
    /// </summary>
    public static bool IsDrawn(AtkUnitBase* addon)
    {
        if (addon == null ||
            !addon->IsAddonAndNodesReady() ||
            (addon->Flags1A0 & 0x14) != 0x14 ||
            (addon->VisibilityFlags & 0xFFF) != 0 ||
            addon->Alpha == 0 ||
            addon->RootNode == null ||
            !addon->RootNode->IsVisible())
        {
            return false;
        }

        var manager = RaptureAtkUnitManager.Instance();
        return manager == null ||
               !manager->Flags.HasFlag(AtkUnitManagerFlags.UiHidden) ||
               addon->IgnoreUIDisplayMode;
    }
}

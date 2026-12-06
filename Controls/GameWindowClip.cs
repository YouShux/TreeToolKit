using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Bounds = FFXIVClientStructs.FFXIV.Common.Math.Bounds;

namespace TreeToolKit;

public static unsafe class GameWindowClip
{
    private static readonly List<(Vector2 Min, Vector2 Max)> Regions   = [];
    private static int                                       LastFrame = -1;
    private static long                                      LastRefreshTick;
    private static Vector2                                   LastViewportPos;
    private static Vector2                                   LastViewportSize;

    public static IReadOnlyList<(Vector2 Min, Vector2 Max)> GetVisibleRegions()
    {
        var frame = ImGui.GetFrameCount();
        if (LastFrame == frame)
        {
            return Regions;
        }
        var viewport = ImGui.GetMainViewport();
        var now = Environment.TickCount64;
        if (Regions.Count > 0 && now - LastRefreshTick < 100 &&
            LastViewportPos == viewport.Pos && LastViewportSize == viewport.Size)
        {
            LastFrame = frame;
            return Regions;
        }
        LastFrame        = frame;
        LastRefreshTick  = now;
        LastViewportPos  = viewport.Pos;
        LastViewportSize = viewport.Size;
        Regions.Clear();
        Regions.Add((viewport.Pos, viewport.Pos + viewport.Size));
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
        {
            return Regions;
        }

        var stage = AtkStage.Instance();
        var screenSize = stage != null
            ? new Vector2(stage->ScreenSize.Width, stage->ScreenSize.Height)
            : Vector2.Zero;

        var units = &manager->AllLoadedUnitsList;
        for (var index = 0; index < units->Count; index++)
        {
            var addon = units->Entries[index].Value;
            if (!IsBlockingWindow(addon, screenSize, out var bounds))
            {
                continue;
            }

            var minimum = viewport.Pos + new Vector2(bounds.Pos1.X, bounds.Pos1.Y);
            var maximum = viewport.Pos + new Vector2(bounds.Pos2.X, bounds.Pos2.Y);
            for (var regionIndex = Regions.Count - 1; regionIndex >= 0; regionIndex--)
            {
                var region = Regions[regionIndex];
                var min = Vector2.Max(region.Min, minimum);
                var max = Vector2.Min(region.Max, maximum);
                if (min.X >= max.X || min.Y >= max.Y)
                {
                    continue;
                }
                Regions.RemoveAt(regionIndex);
                Add(region.Min, new Vector2(region.Max.X, min.Y));
                Add(new Vector2(region.Min.X, max.Y), region.Max);
                Add(new Vector2(region.Min.X, min.Y), new Vector2(min.X, max.Y));
                Add(new Vector2(max.X, min.Y), new Vector2(region.Max.X, max.Y));
            }
        }
        return Regions;
    }

    public static bool IsCoveredByWindow
    (
        AtkUnitBase* source,
        Vector2      minimum,
        Vector2      maximum
    )
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null || source == null)
            return false;

        var stage = AtkStage.Instance();
        var screenSize = stage != null
            ? new Vector2(stage->ScreenSize.Width, stage->ScreenSize.Height)
            : Vector2.Zero;

        var units = &manager->AllLoadedUnitsList;
        for (var index = 0; index < units->Count; index++)
        {
            var addon = units->Entries[index].Value;
            if (addon == null || addon == source ||
                !IsInFrontOf(addon, source) ||
                !IsBlockingWindow(addon, screenSize, out var bounds))
                continue;

            if (minimum.X < bounds.Pos2.X && maximum.X > bounds.Pos1.X &&
                minimum.Y < bounds.Pos2.Y && maximum.Y > bounds.Pos1.Y)
                return true;
        }
        return false;
    }

    // 仅将普通窗口/弹窗层（0-indexed DepthLayer 0..5）内真实可见且非全屏穿透的窗口计入遮挡，
    // 遵循原生 CheckWindowCollisionAtCoords 的可见与碰撞标记，避免系统浮层/隐藏组件误判。
    private static bool IsBlockingWindow
    (
        AtkUnitBase* addon,
        Vector2      screenSize,
        out Bounds   bounds
    )
    {
        bounds = default;
        if (addon == null ||
            (addon->UiFlags & UiFlags.Chat) != 0 ||
            (addon->Flags1A0 & 0x14) != 0x14 ||
            !addon->IsVisible ||
            addon->Alpha == 0 ||
            addon->RootNode == null ||
            !addon->RootNode->IsVisible() ||
            (addon->VisibilityFlags & 0xFFF) != 0 ||
            addon->DepthLayer >= 6)
        {
            return false;
        }

        var hasWindowNode = addon->WindowNode != null && addon->WindowNode->IsVisible();
        if (!hasWindowNode)
        {
            if ((addon->Flags1A3 & 0x40) != 0 ||
                addon->WindowCollisionNode == null ||
                !addon->WindowCollisionNode->AtkResNode.IsVisible() ||
                (addon->WindowCollisionNode->AtkResNode.DrawFlags & 0x40000) != 0)
            {
                return false;
            }
        }

        Bounds windowBounds;
        addon->GetWindowBounds(&windowBounds);
        var width = windowBounds.Pos2.X - windowBounds.Pos1.X;
        var height = windowBounds.Pos2.Y - windowBounds.Pos1.Y;
        if (width <= 0f || height <= 0f)
        {
            return false;
        }

        if (!hasWindowNode && screenSize.X > 0f && screenSize.Y > 0f &&
            width >= screenSize.X - 2f && height >= screenSize.Y - 2f)
        {
            return false;
        }

        bounds = windowBounds;
        return true;
    }

    // 游戏 UpdateDrawOrderIndexes 从顶层向下、同层从前向后递增分配 DrawOrderIndex，值越小越靠前。
    private static bool IsInFrontOf
    (
        AtkUnitBase* candidate,
        AtkUnitBase* source
    )
    {
        if (candidate->DepthLayer != source->DepthLayer)
            return candidate->DepthLayer > source->DepthLayer;

        return candidate->DrawOrderIndex != 0 && source->DrawOrderIndex != 0 &&
               candidate->DrawOrderIndex < source->DrawOrderIndex;
    }

    private static void Add
    (
        Vector2 min,
        Vector2 max
    )
    {
        if (min.X < max.X && min.Y < max.Y)
        {
            Regions.Add((min, max));
        }
    }
}

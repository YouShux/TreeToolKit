using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes.Components;

namespace TreeToolKit;

public sealed unsafe class SafeDropDownNode<T> : DropDownNode<T>
{
    public SafeDropDownNode()
    {
        base.OnCollapsed = HandleCollapsed;
        base.OnUncollapsed = HandleUncollapsed;
    }

    public new Action? OnCollapsed { get; set; }
    public new Action? OnUncollapsed { get; set; }

    public new List<T> Options
    {
        get => base.Options;
        set
        {
            base.Options = value;
            SynchronizeAddon();
        }
    }

    public new int MaxListOptions
    {
        get => base.MaxListOptions;
        set
        {
            base.MaxListOptions = value;
            SynchronizeAddon();
        }
    }

    public void ClosePopup()
    {
        if (IsCollapsed)
            return;

        var enabled = IsEnabled;
        IsEnabled = true;
        try
        {
            Collapse(false);
        }
        finally
        {
            IsEnabled = enabled;
        }
    }

    private void HandleCollapsed()
    {
        SynchronizeAddon();
        OnCollapsed?.Invoke();
    }

    private void HandleUncollapsed()
    {
        SynchronizeAddon();
        OnUncollapsed?.Invoke();
    }

    private void SynchronizeAddon()
    {
        var manager = RaptureAtkUnitManager.Instance();
        var addon = manager is null ? null : manager->GetAddonByNode(this);
        if (addon is null || addon->RootNode is null)
            return;

        ushort childCount = 0;
        for (var child = addon->RootNode->ChildNode; child is not null; child = child->PrevSiblingNode)
            childCount++;
        addon->RootNode->ChildCount = childCount;
        NativeNodeDetach.UpdateNodeLists(addon);
    }
}

using System.Reflection;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Extensions;
using KamiToolKit.Core.Primitives;

namespace TreeToolKit;

public static unsafe class NativeNodeDetach
{
    private static readonly FieldInfo ChildNodesField = typeof(NodeBase).GetField("ChildNodes", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(NodeBase).FullName, "ChildNodes");

    private static readonly PropertyInfo ParentUldManagerProperty = typeof(NodeBase).GetProperty("ParentUldManager", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMemberException(typeof(NodeBase).FullName, "ParentUldManager");

    public static bool DetachAndDestroy(NodeBase? node)
    {
        if (node is null)
            return false;

        AtkResNode* nativeNode = node;
        if (nativeNode is null)
            return false;

        ThreadSafety.AssertMainThread();
        node.HideTooltip();
        ClearInteractionState(nativeNode);
        var ownerAddon = GetOwnerAddon(nativeNode);
        var ownerUldManager = RestoreUldManagerOwnership(node);
        DestroyManagedChildren(node);

        if (node is ComponentNode component)
        {
            // Deinitialize 仍会使用碰撞根；从托管递归和 ULD 对象表移交出来，保持其存活到组件析构结束。
            var collision = component.CollisionNode;
            AtkResNode* collisionNode = collision;
            RestoreUldManagerOwnership(collision);
            collision.DetachNode();
            collisionNode->ParentNode = nativeNode;
            var children = (List<NodeBase>)ChildNodesField.GetValue(component)!;
            children.Remove(collision);
            try
            {
                component.Dispose();
                if ((AtkResNode*)component is not null)
                {
                    children.Add(collision);
                    throw new InvalidOperationException("KamiToolKit component disposal did not complete.");
                }

                // 组件已释放，碰撞根不再通过已失效的父节点、组件或 ULD 指针解绑。
                collisionNode->ParentNode = null;
                collision.LinkedComponent = null;
                collision.Dispose();
                if ((AtkResNode*)collision is not null)
                    throw new InvalidOperationException("KamiToolKit collision root disposal did not complete.");
            }
            finally
            {
                RefreshOwnerNodeLists(ownerUldManager, ownerAddon);
            }
            return true;
        }

        try
        {
            node.DetachNode();
            nativeNode->Destroy(true);
        }
        finally
        {
            RefreshOwnerNodeLists(ownerUldManager, ownerAddon);
        }
        return true;
    }

    // 节点的原生 Destroy 不会释放 Component，使用保留内部根节点的完整组件释放路径。
    public static void DetachAndDestroyComponent(ComponentNode? node) => DetachAndDestroy(node);

    private static void DestroyManagedChildren(NodeBase node)
    {
        if (ChildNodesField.GetValue(node) is not List<NodeBase> children)
            throw new InvalidOperationException("KamiToolKit managed node ownership is unavailable.");

        foreach (var child in children.ToArray())
        {
            if (node is ComponentNode component && ReferenceEquals(child, component.CollisionNode))
                DestroyManagedChildren(child);
            else
                DetachAndDestroy(child);
        }
    }

    // 清理交互态并补齐子树 ParentUldManager 后交由上游 Dispose 完成对象表移除、拆挂与绘制列表重建，再同步刷新宿主碰撞列表。
    public static bool DetachAndDispose(NodeBase? node)
    {
        if (node is null)
        {
            return false;
        }

        AtkResNode* nativeNode = node;
        if (nativeNode is null)
        {
            node.Dispose();
            return false;
        }

        ThreadSafety.AssertMainThread();
        node.HideTooltip();
        ClearInteractionState(nativeNode);

        var ownerAddon = GetOwnerAddon(nativeNode);
        RestoreSubtreeUldManagerOwnership(node);

        try
        {
            node.Dispose();
        }
        finally
        {
            RefreshOwnerAddonLists(ownerAddon);
        }

        return true;
    }

    private static void RestoreSubtreeUldManagerOwnership(NodeBase node)
    {
        if ((AtkResNode*)node is null)
            return;

        RestoreUldManagerOwnership(node);
        if (ChildNodesField.GetValue(node) is not List<NodeBase> children)
            throw new InvalidOperationException("KamiToolKit managed node ownership is unavailable.");

        foreach (var child in children)
            RestoreSubtreeUldManagerOwnership(child);
    }

    private static AtkUldManager* RestoreUldManagerOwnership(NodeBase node)
    {
        AtkResNode* nativeNode = node;
        if (nativeNode is null)
            return null;

        AtkUldManager* owner = null;

        for (var parent = nativeNode->ParentNode; parent is not null; parent = parent->ParentNode)
        {
            if (parent->GetNodeType() is not NodeType.Component)
                continue;

            var component = ((AtkComponentNode*)parent)->Component;
            if (component is not null)
                owner = &component->UldManager;
            break;
        }

        if (owner is null)
        {
            var addon = GetOwnerAddon(nativeNode);
            if (addon is not null)
                owner = &addon->UldManager;
        }

        ParentUldManagerProperty.SetValue(node, Pointer.Box(owner, typeof(AtkUldManager*)));
        return owner;
    }

    private static AtkUnitBase* GetOwnerAddon(AtkResNode* nativeNode)
    {
        if (nativeNode is null)
            return null;

        var unitManager = RaptureAtkUnitManager.Instance();
        return unitManager is null ? null : unitManager->GetAddonByNode(nativeNode);
    }

    private static void RefreshOwnerNodeLists(AtkUldManager* ownerUldManager, AtkUnitBase* ownerAddon)
    {
        RefreshUldManagerDrawList(ownerUldManager);

        if (ownerAddon is not null)
        {
            if (ownerUldManager != &ownerAddon->UldManager)
                RefreshUldManagerDrawList(&ownerAddon->UldManager);

            ownerAddon->UpdateCollisionNodeList(false);
        }
    }

    private static void RefreshOwnerAddonLists(AtkUnitBase* ownerAddon)
    {
        if (ownerAddon is null)
            return;

        RefreshUldManagerDrawList(&ownerAddon->UldManager);
        ownerAddon->UpdateCollisionNodeList(false);
    }

    private static void RefreshUldManagerDrawList(AtkUldManager* manager)
    {
        if (manager is not null &&
            manager->RootNode is not null &&
            manager->ResourceFlags.HasFlag(AtkUldManagerResourceFlag.Initialized))
        {
            manager->UpdateDrawNodeList();
        }
    }

    private static void ClearInteractionState(AtkResNode* nativeNode)
    {
        var stage = AtkStage.Instance();
        if (stage is null)
            return;

        var collisionManager = stage->AtkCollisionManager;
        if (collisionManager is not null)
        {
            var hovered = (AtkResNode*)collisionManager->IntersectingCollisionNode;
            while (hovered is not null && hovered != nativeNode)
                hovered = hovered->ParentNode;
            if (hovered is not null)
            {
                collisionManager->IntersectingCollisionNode = null;
                collisionManager->IntersectingAddon         = null;
            }
        }

        if (stage->AtkInputManager is not null)
        {
            var focused = stage->AtkInputManager->FocusedNode;
            var ancestor = focused;
            while (ancestor is not null && ancestor != nativeNode)
                ancestor = ancestor->ParentNode;
            if (ancestor is not null)
                stage->ClearNodeFocus(focused);
        }

        stage->ClearNodeFocus(nativeNode);
    }

    // KamiToolKit 的列表更新排队到下一帧，拆卸后同一帧的 RequestedUpdate 仍会遍历到已释放的碰撞节点，这里同步重建。
    public static void UpdateNodeLists(AtkUnitBase* addon)
    {
        if (addon == null)
        {
            return;
        }

        addon->UldManager.UpdateDrawNodeList();
        addon->UpdateCollisionNodeList(false);
    }
}

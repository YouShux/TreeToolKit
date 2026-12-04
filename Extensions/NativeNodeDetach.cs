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
        var parent = nativeNode->ParentNode;
        if (parent is not null && parent->GetNodeType() is not NodeType.Component &&
            parent->ChildNode != nativeNode && parent->ChildCount > 0)
            parent->ChildCount--;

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

    // KamiToolKit 拆挂非首子节点时不会减少非组件父节点的 ChildCount，且上游批量释放会在 Unlink 前刷新绘制列表，
    // 导致嵌套组件 UldManager.NodeList 保留已释放节点指针；这里统一清理交互态并在 Dispose 完成后重建受影响列表。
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

        var subtreeNodes = new HashSet<nint>();
        CollectSubtreeNativeNodes(node, subtreeNodes);

        var affectedManagers = new HashSet<nint>();
        var ownerAddon = GetOwnerAddon(nativeNode);
        RestoreSubtreeUldManagerOwnership(node, subtreeNodes, affectedManagers);

        var parent = nativeNode->ParentNode;
        if (parent != null &&
            parent->GetNodeType() is not NodeType.Component &&
            parent->ChildNode != nativeNode &&
            parent->ChildCount > 0)
        {
            parent->ChildCount--;
        }

        try
        {
            node.Dispose();
        }
        finally
        {
            RefreshAffectedNodeLists(affectedManagers, ownerAddon);
        }

        return true;
    }

    private static void CollectSubtreeNativeNodes(NodeBase node, HashSet<nint> subtreeNodes)
    {
        AtkResNode* nativeNode = node;
        if (nativeNode is not null)
            subtreeNodes.Add((nint)nativeNode);

        if (ChildNodesField.GetValue(node) is not List<NodeBase> children)
            throw new InvalidOperationException("KamiToolKit managed node ownership is unavailable.");

        foreach (var child in children)
            CollectSubtreeNativeNodes(child, subtreeNodes);
    }

    private static void RestoreSubtreeUldManagerOwnership
    (
        NodeBase      node,
        HashSet<nint> subtreeNodes,
        HashSet<nint> affectedManagers
    )
    {
        if ((AtkResNode*)node is null)
            return;

        RestoreUldManagerOwnership(node, subtreeNodes, affectedManagers);
        if (ChildNodesField.GetValue(node) is not List<NodeBase> children)
            throw new InvalidOperationException("KamiToolKit managed node ownership is unavailable.");

        foreach (var child in children)
            RestoreSubtreeUldManagerOwnership(child, subtreeNodes, affectedManagers);
    }

    private static AtkUldManager* RestoreUldManagerOwnership
    (
        NodeBase       node,
        HashSet<nint>? subtreeNodes     = null,
        HashSet<nint>? affectedManagers = null
    )
    {
        AtkResNode* nativeNode = node;
        if (nativeNode is null)
            return null;

        AtkUldManager* owner = null;
        AtkResNode* ownerComponentNode = null;

        for (var parent = nativeNode->ParentNode; parent is not null; parent = parent->ParentNode)
        {
            if (parent->GetNodeType() is not NodeType.Component)
                continue;

            var component = ((AtkComponentNode*)parent)->Component;
            if (component is not null)
            {
                owner = &component->UldManager;
                ownerComponentNode = parent;
            }
            break;
        }

        if (owner is null)
        {
            var addon = GetOwnerAddon(nativeNode);
            if (addon is not null)
                owner = &addon->UldManager;
        }

        ParentUldManagerProperty.SetValue(node, Pointer.Box(owner, typeof(AtkUldManager*)));
        if (owner is not null &&
            affectedManagers is not null &&
            (ownerComponentNode is null || subtreeNodes is null || !subtreeNodes.Contains((nint)ownerComponentNode)))
        {
            affectedManagers.Add((nint)owner);
        }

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

    private static void RefreshAffectedNodeLists(HashSet<nint> affectedManagers, AtkUnitBase* ownerAddon)
    {
        foreach (var managerAddress in affectedManagers)
            RefreshUldManagerDrawList((AtkUldManager*)managerAddress);

        if (ownerAddon is not null)
        {
            if (!affectedManagers.Contains((nint)(&ownerAddon->UldManager)))
                RefreshUldManagerDrawList(&ownerAddon->UldManager);

            ownerAddon->UpdateCollisionNodeList(false);
        }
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

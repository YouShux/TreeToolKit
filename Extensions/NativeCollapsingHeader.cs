using Dalamud.Utility;
using KamiToolKit.UI.Nodes.Layout;

namespace TreeToolKit;

/// <summary>同步折叠标题的实际状态与布局。</summary>
public static class NativeCollapsingHeader
{
    /// <summary>在框架线程设置折叠状态，并沿用上游的箭头、布局与切换回调。</summary>
    public static void SetCollapsed(this CollapsingHeaderNode node, bool collapsed)
    {
        ThreadSafety.AssertMainThread();
        node.SetCollapsed(collapsed, false);
    }
}

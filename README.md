# TreeToolKit

Omni Toolbox 的原生界面适配与资源管理库。

本仓库基于上游 `KamiToolKit` 与 `OmenTools` 封装游戏原生窗口、节点、浮层与字体管理能力，供 Omni Toolbox 本体及各类扩展模块统一调用，避免在业务模块中重复处理原生 UI 生命周期细节。

## 基本信息

| 项目 | 说明 |
| --- | --- |
| 版本 | `1.0.0` |
| 目标框架 | `.NET 10 Windows`、`Dalamud API 15` |
| 上游依赖 | `TreeTools`、`KamiToolKit`、`OmenTools` |
| 适用范围 | Omni 原生界面模块、自定义窗口、节点组件与字体管理 |

## 核心能力

| 模块 | 职责说明 |
| --- | --- |
| `Runtime` | 管理本库字体上下文、原生窗口缩放恢复、`KamiToolKit` 接口适配及托管纹理释放 |
| `Extensions` | 提供原生窗口贴附、安全节点解除与释放、Tooltip、折叠标题、图标及纹理区域扩展 |
| `Nodes` | 封装预格式化文本节点与防异常下拉框、列表节点 |
| `Windows` | 提供原生窗口控制、Escape 关闭协调与 `SelectYesno` 确认交互 |
| `Controls` | 提供游戏窗口裁切与遮挡区域辅助 |
| `Fonts` | 统一管理游戏字体、系统安装字体与 Omni UI 字体句柄 |

与 [TreeTools](https://github.com/YouShux/TreeTools) 的职责划分：`TreeTools` 负责宿主运行时、生命周期、任务调度与共享基础设施；`TreeToolKit` 专注于基于 `KamiToolKit` 的游戏原生 UI 资源与行为适配。

## 接入方式

先完成 `KamiToolKit` 初始化，再在框架线程初始化 `TreeToolKit.Runtime`；卸载时先释放业务模块窗口，再等待本库异步释放，最后卸载 `KamiToolKit`。

```csharp
TreeToolKit.Runtime? toolkit = null;

await framework.RunOnFrameworkThread(() =>
{
    toolkit = TreeToolKit.Runtime.Initialize(
        framework,
        pluginInterface.UiBuilder,
        addonLifecycle,
        name => name.StartsWith("MyPlugin", StringComparison.Ordinal),
        exception => pluginLog.Error(exception, "TreeToolKit 初始化失败。"));
});

// 卸载阶段
if (toolkit is not null)
    await toolkit.DisposeAsync();
```

- `ownsAddon` 用于筛选归属当前插件的原生窗口，供缩放恢复与生命周期管理使用。
- 通过 `KamiToolKitPluginInterface.Create` 可在 `KamiToolKit` 初始化前接入独立序列化元数据配置与卸载等待。
- 挂接到游戏原生窗口的自定义节点应使用 `NativeNodeDetach` 在框架线程安全解除并释放。

## 依赖边界

| 接入场景 | 要求 |
| --- | --- |
| Omni 内置与本地模块 | 宿主已内置 `TreeToolKit`、`TreeTools`、`KamiToolKit` 与 `OmenTools`，直接引用命名空间即可 |
| 在线 `.cs` 模块 | 宿主自动提供编译引用，仅需导入 `TreeToolKit` |
| 在线 `.dll` 模块 | 使用与当前宿主一致的依赖版本编译，不将共享库打入模块产物 |
| 独立插件项目 | 需同时引用兼容版本的 `TreeTools`、`KamiToolKit` 与 `OmenTools` |

本仓库仅承接原生界面侧的适配与扩展逻辑；上游 [KamiToolKit](https://github.com/MidoriKami/KamiToolKit) 与 `OmenTools` 保持固定提交，不在上游子模块内维护私有补丁。

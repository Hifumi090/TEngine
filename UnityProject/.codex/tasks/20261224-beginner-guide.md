# 新手引导接入

- 状态：validating（已连接真实 Editor，游戏场景交互待确认）
- 目标：按用户要求从 `origin/feature/unity-6.7-lts`（eddc6446）创建
  `feature/unity-6.7-beginnerguide`，在 GameLogic 中通过现有 UI 模块播放引导。
- 依据：[BeginnerGuide](https://github.com/acced/BeginnerGuide/tree/d0fab19bd5ac8db242c7783d283eff970ec1f0a1)
  的 Manager、DataList 和 Widget 行为。独立实现，不复制上游素材或 UXTools 编辑器。
- 验收：按 ID 起播、跨列表、点击与计时推进、取消与重播；高亮跟随、点击隔离、
  窗口遮挡暂停、关闭释放与 Inspector 预览需在 Unity 中核验。
- 授权：分支和普通源码；不写场景、Prefab、包及设置，不手工生成 meta，不提交推送。
- 决策：为 UIWindow 增加可选的运行时面板创建入口，仍走原有准备、排序和销毁链路。
  以同一份步骤配置驱动代码和 Inspector，不维护第二套 Canvas 管理器。

## 实施与证据

- Unity 6000.7.0f1；接入与验收入口见 [使用说明](../../../Books/BeginnerGuide.md)。
- `git rev-parse HEAD origin/feature/unity-6.7-lts` 一致，`git diff --check` 无输出。
- 使用本机 .NET SDK 9.0.304 的 Roslyn，引用 6000.7.0f1 Unity 托管库、模板缓存的
  UGUI/TMP、真实 WindowAttribute 和临时 UI 接口桩编译引导源码。使用 Unity 自带
  Mono 直接调用 `GuideSequenceTests` 五个 NUnit 方法，5/5 通过。仅为独立逻辑验证，
  非 Unity Test Runner 或完整 GameLogic 编译；临时输出在会话 scratch，不作为项目产物。
- 用户授权配置工具并启动 Unity 验证。使用项目 `.codex/.venv` 的 Python 3.14.6、
  `Tools/unity.exe` 1.4.0。沙箱内批处理因许可初始化失败未完成，随后连接到用户打开的本工作树
  6000.7.0f1 Main Editor（7800），`doctor` 通过（`.codex/runs/20261224T082650Z-68777bc8/report.md`）。
  Unity 已生成 meta 和解决方案，6 个模块脚本及测试均在编译输入中。
- `verify --profile code`：58 项工作流测试通过，两个既有 HtmlToUGUI 文档链接失效，
  默认并行构建退出 1、未报具体编译错误（`.codex/runs/20261224T082709Z-6bebbe5d/report.md`）。
- 改用 `dotnet build UnityProject.sln --nologo -m:1 -v:q -clp:ErrorsOnly` 串行构建完整解决方案，
  退出 0，仍有 CS2008、CS8021 警告。此项不代表整个 `code` 检查通过。
- `verify --profile unity --test-filter GuideSequenceTests --filter-type testName`：
  新增真实 Canvas 和 GuideMask 的射线及跨步按压测试后，编译 compiling → completed，
  EditMode running → completed，6/6 通过，0 跳过；PlayMode 无匹配用例，整体 blocked
  （`.codex/runs/20261224T082851Z-af369027/report.md`）。测试后 Editor 就绪，场景未变脏。
- 当前为未命名场景，未替换场景或保存资源。待在 BattleMainUI 验收三步预览、重播、窗口遮挡及真实按钮穿透。
- 用户反馈 Mask 缺少 CanvasRenderer：GuideMask 声明必需组件，新增首帧 GraphicRaycaster 回归。
  同一筛选器重跑，编译 completed，EditMode 7/7 通过，PlayMode 无匹配用例
  （`.codex/runs/20261224T083510Z-0d78ba76/report.md`）。串行完整解决方案构建 0 错误、31 警告。

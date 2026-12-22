# Unity 6.7 插件集成

- 状态：LTS 公共适配已验证
- 授权：用户在插件审查后要求先修改、提交 LTS，再在 ECS 拉取合并。仅本地提交和合并，不推送、不改写历史。
- 基线：LTS `7464c8a9`，ECS `78736dc9`。不变更插件许可、二进制、原有图集和 IDE 包选择。
- 范围：Unity 6000.7.0f1 后台配置 DOTweenSettings、程序集、已有 DOTween 平台宏及可选 Odin 支持；沿用内嵌 Pipeline，清理重复技能和本地缓存跟踪。
- 验收：GameLogic 可以调用 UI、TMP 和 UniTask 扩展；窗口、Widget 隐藏和销毁释放自身动画。两个分支均做 Editor 批处理回归及解决方案构建，ECS 另验节点生命周期。

## 实施与证据

- Unity 批处理更新 `DOTweenSettings`，调用插件的 `ASMDEFManager.CreateAllASMDEF` 生成三个程序集。对已启用 DOTween 的 17 个目标组补齐 TMP、UniTask 和现有 Odin 宏；未切换平台。内嵌 Pipeline 包是实际解析来源，移除清单中冲突的版本。
- `UIBase.PlayTweenAsync` 使用 `KillAndCancelAwait`。按界面实例取消，不以 Transform 或全局 Kill 清理。窗口使用 Canvas 图层而非 SetActive，隐藏时显式处理子 Widget。
- 测试程序集首轮缺少 `DOTween.dll`（CS0246），显式引用后通过。最终 `Unity.exe -batchmode -nographics -projectPath <UnityProject> -runTests -testPlatform EditMode -assemblyNames TEngine.Resource.Tests` PID 11504 退出 0，`Logs/lts-final.xml` 9/9 通过，无跳过。含进入 Play Mode 的 UI 隐藏、复用、销毁、独立动画及 TMP 断言。
- `UnityEditor.SyncVS.SyncSolution` PID 42900 退出 0。首次 .NET 构建期间 `Temp/Bin` 缺失；Editor 退出后串行 `python UnityProject/.codex/scripts/workflow.py verify --profile code` 解决方案和单元测试通过，文档检查缺 yaml、markdown_it（`.codex/runs/20261222T064335Z-4c3c6bfe/report.md`）。`doctor` 缺 `Tools/unity.exe`，直接运行 Editor 测试不代表 Pipeline 通过。
- 未验证其他平台 Player、HybridCLR 真机或商业插件再分发授权。

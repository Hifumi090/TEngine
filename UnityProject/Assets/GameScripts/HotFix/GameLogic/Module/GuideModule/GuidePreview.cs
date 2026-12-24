#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    [CustomEditor(typeof(GuideList))]
    internal sealed class GuideListEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var list = (GuideList)target;
            if (!Application.isPlaying || UIModule.UIRoot == null || EditorUtility.IsPersistent(list))
            {
                EditorGUILayout.HelpBox("运行游戏后可以在场景实例上预览。预览会替换正在播放的引导。", MessageType.Info);
                return;
            }
            if (GUILayout.Button("从 StartId 播放列表"))
                list.Play();
            if (list.Steps != null)
            {
                foreach (var step in list.Steps)
                {
                    if (step != null && GUILayout.Button($"单步预览：{step.Id}"))
                        GameModule.Guide.Play(new[] { step });
                }
            }
            if (GUILayout.Button("停止引导"))
                GameModule.Guide.Stop();
        }
    }

    internal static class GuidePreview
    {
        [MenuItem("TEngine/新手引导/播放 BattleMainUI 示例", true)]
        private static bool CanPlay() => Application.isPlaying && UIModule.UIRoot != null;

        [MenuItem("TEngine/新手引导/播放 BattleMainUI 示例")]
        private static void Play()
        {
            var battle = UIModule.UIRoot.Find(nameof(BattleMainUI));
            var role = battle?.Find("m_goTopInfo/m_itemRoleInfo") as RectTransform;
            var touch = battle?.Find("m_rectContainer/m_itemTouch") as RectTransform;
            if (!role || !touch)
            {
                Debug.LogWarning("请等待 BattleMainUI 打开并确认角色信息和摇杆节点存在。");
                return;
            }

            GameModule.Guide.Play(new[]
            {
                new GuideStep
                {
                    Id = "role", Target = role, Finish = GuideFinish.Strong,
                    Title = "角色状态", Text = "点击高亮区域查看下一步", Pulse = true,
                    Gesture = GuideGesture.Tap
                },
                new GuideStep
                {
                    Id = "move", Target = touch, Shape = GuideShape.Circle,
                    Finish = GuideFinish.Middle, Title = "移动", Text = "拖动摇杆移动，点击任意位置继续",
                    Gesture = GuideGesture.Drag, DragOffset = new Vector2(54, 54)
                },
                new GuideStep
                {
                    Id = "ready", Finish = GuideFinish.Weak, Duration = 2,
                    Text = "试着移动一下吧！", Mask = Color.clear
                }
            });
        }

        [MenuItem("TEngine/新手引导/停止播放", true)]
        private static bool CanStop() => CanPlay() && GameModule.Guide.IsPlaying;

        [MenuItem("TEngine/新手引导/停止播放")]
        private static void Stop() => GameModule.Guide.Stop();
    }
}
#endif

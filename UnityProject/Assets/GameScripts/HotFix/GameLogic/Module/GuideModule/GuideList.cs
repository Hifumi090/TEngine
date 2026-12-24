using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace GameLogic
{
    public enum GuideShape { Rectangle, Circle, Ellipse }
    public enum GuideGesture { None, Tap, Hold, SlideLeft, SlideRight, SlideUp, SlideDown, Drag, Rotate }

    [Serializable]
    public struct GuideKeyCue
    {
        [Min(0)] public float Time;
        public string Keys;
        public Sprite Illustration;
    }

    [Serializable]
    public sealed class GuideStep
    {
        public string Id;
        public GuideFinish Finish;
        public float Duration = 3;
        public RectTransform Target;
        public GuideShape Shape;
        [Min(0)] public float Padding = 8;
        public Color Mask = new Color(0, 0, 0, 0.65f);
        public Color Accent = new Color(1, 0.8f, 0.25f);
        [Min(0)] public float Stroke = 3;
        public bool Pulse;
        public bool Arrow = true;

        public string Title;
        [TextArea] public string Text;
        public Color TextBackground = new Color(0.07f, 0.09f, 0.14f, 0.96f);
        public Sprite TextFrame;
        public TMP_FontAsset TmpFont;
        public Font Font;
        public Vector2 TextOffset;
        public GuideKeyCue[] Gamepad;
        public GuideGesture Gesture;
        public Sprite GestureSprite;
        public Vector2 DragOffset = new Vector2(120, 0);
        [Min(0.1f)] public float Period = 1;
        public AnimationCurve Motion;
        public RectTransform CustomContent;
        public UnityEvent OnClick = new UnityEvent();
    }

    /// <summary>可选的场景配置入口，不自动启动或注册；也可以直接在业务代码构造步骤。</summary>
    public sealed class GuideList : MonoBehaviour
    {
        public GuideStep[] Steps;
        public string StartId;

        [ContextMenu("播放引导（运行时）")]
        public void Play()
        {
            if (Application.isPlaying)
                GameModule.Guide.Play(Steps, StartId);
        }
    }
}

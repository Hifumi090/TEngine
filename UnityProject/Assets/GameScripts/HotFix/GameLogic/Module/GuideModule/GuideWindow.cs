using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [Window(UILayer.Tips, hideTimeToClose: 0)]
    internal sealed class GuideWindow : UIWindow
    {
        private readonly Vector3[] _corners = new Vector3[4];
        private GuideModule _owner;
        private GuideStep _step;
        private GuideMask _mask;
        private RectTransform _content;
        private RectTransform _bubble;
        private RectTransform _arrow;
        private RectTransform _gesture;
        private Text _label;
        private TextMeshProUGUI _tmp;
        private Image _gamepad;
        private string _message;
        private int _cue;
        private bool _needsTarget;

        internal bool HasTarget => !_needsTarget ||
            (_step.Target != null && _step.Target.gameObject.activeInHierarchy &&
             _step.Target.IsChildOf(UIModule.UIRoot) &&
             _step.Target.GetComponentInParent<Canvas>() is Canvas canvas &&
             canvas.isActiveAndEnabled && canvas.gameObject.layer != UIModule.WINDOW_HIDE_LAYER);

        protected override GameObject CreateRuntimePanel(Transform parent)
        {
            var root = CreateRect("Guide", parent);
            Stretch(root);
            root.gameObject.AddComponent<Canvas>();
            root.gameObject.AddComponent<GraphicRaycaster>();
            return root.gameObject;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = UIModule.WINDOW_SHOW_LAYER };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static Image ImagePart(string name, Transform parent, Color color, Vector2 size)
        {
            var image = CreateRect(name, parent).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            image.rectTransform.sizeDelta = size;
            return image;
        }

        protected override void OnCreate()
        {
            var mask = CreateRect("Mask", transform);
            Stretch(mask);
            _mask = mask.gameObject.AddComponent<GuideMask>();
        }

        protected override void OnRefresh()
        {
            _owner = (GuideModule)UserData;
            _mask.Clicked = _owner.Click;
            _owner.Attach(this);
        }

        protected override void OnUpdate() => _owner.Update(Time.unscaledDeltaTime);

        protected override void OnDestroy()
        {
            if (_mask != null)
            {
                _mask.Clicked = null;
                _mask.raycastTarget = false;
            }
            _owner?.Detached(this);
            _owner = null;
        }

        internal void ShowStep(GuideStep step)
        {
            if (_content != null)
            {
                _content.gameObject.SetActive(false);
                Object.Destroy(_content.gameObject);
            }
            _step = step;
            _needsTarget = step.Finish == GuideFinish.Strong || step.Finish == GuideFinish.Manual ||
                           !ReferenceEquals(step.Target, null);
            _mask.Begin(step);
            _content = CreateRect(step.Id, transform);
            Stretch(_content);
            _content.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            _arrow = null;
            _gesture = null;
            _label = null;
            _tmp = null;
            _gamepad = null;
            _cue = -1;
            _message = string.IsNullOrEmpty(step.Title) ? step.Text : $"{step.Title}\n{step.Text}";

            if (step.Arrow && _needsTarget)
            {
                _arrow = ImagePart("Arrow", _content, step.Accent, new Vector2(4, 36)).rectTransform;
                foreach (int side in new[] { -1, 1 })
                {
                    var wing = ImagePart("Wing", _arrow, step.Accent, new Vector2(4, 18)).rectTransform;
                    wing.anchoredPosition = new Vector2(side * 5, -12);
                    wing.localRotation = Quaternion.Euler(0, 0, -side * 40);
                }
            }

            if (step.Gesture != GuideGesture.None)
            {
                var icon = ImagePart("Gesture", _content, step.GestureSprite ? Color.white : step.Accent,
                    Vector2.one * (step.GestureSprite ? 72 : 20));
                icon.sprite = step.GestureSprite;
                icon.preserveAspect = true;
                _gesture = icon.rectTransform;
            }

            if (step.CustomContent != null)
            {
                var custom = Object.Instantiate(step.CustomContent, _content, false);
                custom.gameObject.SetActive(true);
            }
            if (step.Gamepad != null && step.Gamepad.Length > 0)
            {
                _gamepad = ImagePart("Gamepad", _content, Color.white, new Vector2(240, 120));
                _gamepad.preserveAspect = true;
                _gamepad.enabled = false;
                _gamepad.rectTransform.anchorMin = _gamepad.rectTransform.anchorMax = new Vector2(0.5f, 0);
                _gamepad.rectTransform.anchoredPosition = Vector2.up * 90;
            }
            CreateMessage();
            Render(0);
        }

        private void CreateMessage()
        {
            var background = ImagePart("Message", _content, _step.TextBackground, new Vector2(480, 144));
            background.sprite = _step.TextFrame;
            if (background.sprite != null)
                background.type = Image.Type.Sliced;
            _bubble = background.rectTransform;
            var text = CreateRect("Text", _bubble);
            Stretch(text);
            text.sizeDelta = new Vector2(-32, -20);
            if (_step.TmpFont != null)
            {
                _tmp = text.gameObject.AddComponent<TextMeshProUGUI>();
                _tmp.font = _step.TmpFont;
                _tmp.alignment = TextAlignmentOptions.Center;
                _tmp.enableAutoSizing = true;
                _tmp.fontSizeMin = 14;
                _tmp.fontSizeMax = 28;
                _tmp.raycastTarget = false;
            }
            else
            {
                _label = text.gameObject.AddComponent<Text>();
                _label.font = _step.Font != null ? _step.Font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _label.alignment = TextAnchor.MiddleCenter;
                _label.resizeTextForBestFit = true;
                _label.resizeTextMinSize = 14;
                _label.resizeTextMaxSize = 28;
                _label.raycastTarget = false;
            }
            SetMessage(_message);
        }

        private void SetMessage(string message)
        {
            _bubble.gameObject.SetActive(!string.IsNullOrEmpty(message));
            if (_tmp != null)
                _tmp.text = message;
            else
                _label.text = message;
        }

        private Rect GetHole()
        {
            var target = _step.Target;
            if (target == null)
                return default;
            target.GetWorldCorners(_corners);
            Vector2 min = rectTransform.InverseTransformPoint(_corners[0]);
            Vector2 max = min;
            for (int i = 1; i < _corners.Length; i++)
            {
                Vector2 p = rectTransform.InverseTransformPoint(_corners[i]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            var size = max - min + Vector2.one * (2 * Mathf.Max(0, _step.Padding));
            if (_step.Shape == GuideShape.Circle)
                size = Vector2.one * Mathf.Max(size.x, size.y);
            return new Rect((min + max - size) / 2, size);
        }

        internal void Render(float seconds)
        {
            var hole = GetHole();
            float phase = Mathf.Repeat(seconds / Mathf.Max(0.1f, _step.Period), 1);
            float pulse = Mathf.Sin(phase * Mathf.PI);
            _mask.SetHole(hole, Mathf.Max(0, _step.Stroke) * (_step.Pulse ? 1 + pulse : 1));

            var cues = _step.Gamepad;
            while (cues != null && _cue + 1 < cues.Length && cues[_cue + 1].Time <= seconds)
            {
                var cue = cues[++_cue];
                SetMessage(string.IsNullOrEmpty(cue.Keys) ? _message : $"{_message}\n{cue.Keys}");
                _gamepad.sprite = cue.Illustration;
                _gamepad.enabled = cue.Illustration != null;
            }

            var bounds = rectTransform.rect;
            var half = Vector2.Min(new Vector2(240, 72), bounds.size * 0.45f);
            _bubble.sizeDelta = half * 2;
            int side = hole.center.y > 0 ? -1 : 1;
            var edge = hole.center + Vector2.up * (side * hole.height * 0.5f);
            var pos = _step.TextOffset;
            if (_needsTarget)
                pos += edge + Vector2.up * (side * (half.y + 64));
            _bubble.anchoredPosition = Vector2.Max(bounds.min + half, Vector2.Min(pos, bounds.max - half));
            if (_arrow != null)
            {
                _arrow.anchoredPosition = edge + Vector2.up * (side * (28 + 6 * pulse));
                _arrow.localRotation = Quaternion.Euler(0, 0, side > 0 ? 0 : 180);
            }
            if (_gesture != null)
                AnimateGesture(hole.center, phase, pulse);
        }

        private void AnimateGesture(Vector2 center, float phase, float pulse)
        {
            float t = _step.Motion != null && _step.Motion.length > 0 ? _step.Motion.Evaluate(phase) : phase;
            var offset = Vector2.zero;
            switch (_step.Gesture)
            {
                case GuideGesture.Tap: _gesture.localScale = Vector3.one * (1 - 0.4f * pulse); break;
                case GuideGesture.Hold: _gesture.localScale = Vector3.one * (phase < 0.85f ? 0.65f : 1); break;
                case GuideGesture.SlideLeft: offset = Vector2.left * 100 * t; break;
                case GuideGesture.SlideRight: offset = Vector2.right * 100 * t; break;
                case GuideGesture.SlideUp: offset = Vector2.up * 100 * t; break;
                case GuideGesture.SlideDown: offset = Vector2.down * 100 * t; break;
                case GuideGesture.Drag: offset = _step.DragOffset * t; break;
                case GuideGesture.Rotate: offset = Quaternion.Euler(0, 0, 360 * t) * Vector3.right * 48; break;
            }
            _gesture.anchoredPosition = center + offset;
        }
    }
}

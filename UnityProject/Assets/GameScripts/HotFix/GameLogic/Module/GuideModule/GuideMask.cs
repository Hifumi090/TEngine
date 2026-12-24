using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    // 镂空和输入共用面板局部坐标，避免改动目标的层级、材质或按钮监听。
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class GuideMask : Graphic, IPointerDownHandler, IPointerClickHandler
    {
        private GuideStep _step;
        private Rect _hole;
        private float _stroke;
        private int? _pressed;
        internal System.Action Clicked;

        internal void Begin(GuideStep step)
        {
            _step = step;
            _pressed = null;
            raycastTarget = step.Finish != GuideFinish.Weak;
            color = step.Mask;
            SetVerticesDirty();
        }

        internal void SetHole(Rect hole, float stroke)
        {
            if (_hole == hole && _stroke == stroke)
                return;
            _hole = hole;
            _stroke = stroke;
            SetVerticesDirty();
        }

        private bool Inside(Vector2 screen, Camera camera)
        {
            return _step.Target != null && _step.Target.gameObject.activeInHierarchy &&
                   RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, camera, out var point) &&
                   Contains(_hole, _step.Shape, point);
        }

        internal static bool Contains(Rect hole, GuideShape shape, Vector2 point)
        {
            if (!hole.Contains(point))
                return false;
            if (shape == GuideShape.Rectangle)
                return true;
            Vector2 p = point - hole.center;
            return new Vector2(2 * p.x / hole.width, 2 * p.y / hole.height).sqrMagnitude <= 1;
        }

        public override bool Raycast(Vector2 sp, Camera eventCamera)
        {
            if (_step == null || !base.Raycast(sp, eventCamera))
                return false;
            if (_step.Finish != GuideFinish.Manual)
                return true;
            return !Inside(sp, eventCamera) || !RectTransformUtility.RectangleContainsScreenPoint(
                _step.Target, sp, eventCamera);
        }

        private bool Accept(PointerEventData data)
        {
            return _step != null && data.button == PointerEventData.InputButton.Left &&
                   (_step.Finish == GuideFinish.Middle ||
                    _step.Finish == GuideFinish.Strong && Inside(data.position, data.pressEventCamera));
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (Accept(data))
                _pressed = data.pointerId;
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (_pressed != data.pointerId || !Accept(data))
                return;
            _pressed = null;
            Clicked?.Invoke();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds = rectTransform.rect;
            if (_step == null || _hole.width <= 0 || _hole.height <= 0)
            {
                mesh.AddVert(bounds.min, color, Vector2.zero);
                mesh.AddVert(new Vector2(bounds.xMin, bounds.yMax), color, Vector2.zero);
                mesh.AddVert(bounds.max, color, Vector2.zero);
                mesh.AddVert(new Vector2(bounds.xMax, bounds.yMin), color, Vector2.zero);
                mesh.AddTriangle(0, 1, 2);
                mesh.AddTriangle(0, 2, 3);
                return;
            }

            // 外环覆盖整个视口；沿相同方向采样内环与描边，圆和椭圆无需专用 Shader。
            var center = _hole.center;
            float radius = (bounds.center - center).magnitude + bounds.size.magnitude + _hole.size.magnitude + _stroke;
            bool square = _step.Shape == GuideShape.Rectangle;
            int count = square ? 4 : 64;
            for (int i = 0; i <= count; i++)
            {
                float angle = Mathf.PI * (0.25f + (i % count) * 2f / count);
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (square)
                    direction *= Mathf.Sqrt(2);
                var inner = center + Vector2.Scale(direction, _hole.size * 0.5f);
                var edge = inner + direction * _stroke;
                mesh.AddVert(center + direction * radius, color, Vector2.zero);
                mesh.AddVert(edge, color, Vector2.zero);
                mesh.AddVert(edge, _step.Accent, Vector2.zero);
                mesh.AddVert(inner, _step.Accent, Vector2.zero);
                if (i == 0)
                    continue;
                int j = 4 * (i - 1);
                mesh.AddTriangle(j, j + 1, j + 4);
                mesh.AddTriangle(j + 4, j + 1, j + 5);
                mesh.AddTriangle(j + 2, j + 3, j + 6);
                mesh.AddTriangle(j + 6, j + 3, j + 7);
            }
        }
    }
}

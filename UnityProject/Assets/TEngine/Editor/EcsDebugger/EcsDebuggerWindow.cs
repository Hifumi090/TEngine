#if ODIN_INSPECTOR
using System.Collections.Generic;
using ECS;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace TEngine.Editor
{
    /// <summary>只在 Play Mode 查看 ECS，不通过 GameModule.Ecs 触发懒加载。</summary>
    public sealed class EcsDebuggerWindow : EditorWindow
    {
        private readonly List<EcsNode> _nodes = new();
        private readonly List<(object Value, int Parent)> _rows = new();
        private readonly List<(object Value, int Parent)> _buffer = new();
        private OdinMenuTree _menu;
        private PropertyTree _inspector;
        private object _selected;
        private Vector2 _scroll;
        private double _nextRefresh;
        private int _entityCount;
        private int _componentCount;
        private int _systemCount;

        [MenuItem("TEngine/Debugger/ECS Debugger")]
        private static void Open()
        {
            var window = GetWindow<EcsDebuggerWindow>("ECS Debugger");
            window.minSize = new Vector2(640, 320);
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Clear();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            Clear();
            Repaint();
        }

        private void Clear()
        {
            Select(null);
            if (OdinMenuTree.ActiveMenuTree == _menu) OdinMenuTree.ActiveMenuTree = null;
            _menu = null;
            _nodes.Clear();
            _rows.Clear();
            _buffer.Clear();
            _entityCount = _componentCount = _systemCount = 0;
            _nextRefresh = 0;
        }

        private void OnInspectorUpdate()
        {
            if (EditorApplication.isPlaying && EditorApplication.timeSinceStartup >= _nextRefresh)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("进入 Play Mode 后查看 ECS 节点、实体与系统。", MessageType.Info);
                return;
            }

            // 只在 Layout 阶段换树，保证同一轮 IMGUI 的布局和绘制使用相同的对象。
            if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= _nextRefresh)
            {
                Refresh();
                _nextRefresh = EditorApplication.timeSinceStartup + 0.25;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(EditorApplication.isPaused ? "已暂停" : "运行中", EditorStyles.boldLabel, GUILayout.Width(60));
                GUILayout.Label($"节点 {_nodes.Count}    实体 {_entityCount}    组件 {_componentCount}    系统 {_systemCount}");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("刷新", EditorStyles.toolbarButton)) _nextRefresh = 0;
            }
            if (_menu == null)
            {
                EditorGUILayout.HelpBox("暂无运行中的节点。请在业务中调用 GameModule.Ecs.CreateNode。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(position.width * 0.4f, 270, 480))))
                {
                    _menu.DrawMenuTree();
                }
                using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll, EditorStyles.helpBox))
                {
                    _scroll = scroll.scrollPosition;
                    if (Event.current.type == EventType.Layout) Select(_menu.Selection.SelectedValue);
                    DrawDetails();
                }
            }
        }

        private void Refresh()
        {
            _nodes.Clear();
            if (ModuleSystem.TryGetModule<IEcsModule>(out var ecs)) ecs.GetDebugNodes(_nodes);
            _entityCount = _componentCount = _systemCount = 0;
            _buffer.Clear();
            foreach (var node in _nodes)
            {
                _entityCount += node.AllEntities.Count;
                _systemCount += node.AllSystems.Count;
                AddEntity(node, -1);
            }

            // 比较引用而不是 ID：同一节点编号和实体 ID 均可能在两次刷新间被复用。
            bool changed = _rows.Count != _buffer.Count;
            for (int i = 0; !changed && i < _rows.Count; i++)
            {
                changed = !ReferenceEquals(_rows[i].Value, _buffer[i].Value) || _rows[i].Parent != _buffer[i].Parent;
            }
            if (changed)
            {
                _rows.Clear();
                _rows.AddRange(_buffer);
                RebuildMenu();
            }
            _buffer.Clear();
        }

        private void AddEntity(EcsEntity entity, int parent)
        {
            int index = _buffer.Count;
            _buffer.Add((entity, parent));
            if (entity is EcsNode node)
            {
                int group = _buffer.Count;
                _buffer.Add((node.AllSystems, index));
                foreach (var system in node.AllSystems.Values) _buffer.Add((system, group));
            }
            _componentCount += entity.Components.Count;
            foreach (var component in entity.Components.Values) _buffer.Add((component, index));
            foreach (var child in entity.Id2Children.Values) AddEntity(child, index);
        }

        private void RebuildMenu()
        {
            var previous = _menu?.Selection.SelectedValue;
            var config = _menu?.Config ?? new OdinMenuTreeDrawingConfig
            {
                DrawSearchToolbar = true,
                UseCachedExpandedStates = false
            };
            var expanded = new HashSet<object>();
            if (_menu != null)
            {
                if (OdinMenuTree.ActiveMenuTree == _menu) OdinMenuTree.ActiveMenuTree = null;
                foreach (var item in _menu.EnumerateTree(false))
                {
                    if (item.Toggled) expanded.Add(item.Value);
                }
            }

            _menu = _rows.Count == 0 ? null : new OdinMenuTree(false, config);
            if (_menu == null)
            {
                Select(null);
                return;
            }

            var items = new List<OdinMenuItem>(_rows.Count);
            OdinMenuItem selection = null;
            foreach (var (value, parent) in _rows)
            {
                string label = value switch
                {
                    EcsNode node => $"节点 {node.EcsTypeId}   ·   {node.AllEntities.Count} 实体",
                    EcsEntity entity => $"{entity.GetType().Name}  #{entity.Id}",
                    EcsComponent => $"组件  {value.GetType().Name}",
                    Dictionary<System.Type, IEcsSystem> systems => $"系统 ({systems.Count})",
                    _ => value.GetType().Name
                };
                var item = new OdinMenuItem(_menu, label, value);
                if (parent < 0) _menu.MenuItems.Add(item);
                else items[parent].ChildMenuItems.Add(item);
                items.Add(item);
                if (ReferenceEquals(value, previous)) selection = item;
            }
            _menu.UpdateMenuTree();
            foreach (var item in items)
            {
                item.Toggled = expanded.Contains(item.Value) || (previous == null && item.Value is EcsNode);
            }
            var target = selection ?? items[0];
            target.Select(false);
            if (selection == null) target.Toggled = true;
            Select(_menu.Selection.SelectedValue);
        }

        private void Select(object value)
        {
            if (ReferenceEquals(_selected, value)) return;
            _inspector?.Dispose();
            _inspector = null;
            _selected = value;
            _scroll = Vector2.zero;
            if (value is EcsComponent or IEcsSystem || value is EcsEntity and not EcsNode)
            {
                _inspector = PropertyTree.Create(value);
            }
        }

        private void DrawDetails()
        {
            if (_selected == null) return;
            if (_selected is Dictionary<System.Type, IEcsSystem> systems)
            {
                EditorGUILayout.LabelField($"注册系统 ({systems.Count})", EditorStyles.boldLabel);
                foreach (var system in systems.Values)
                {
                    EditorGUILayout.LabelField(system.GetType().Name, system.EntityType.Name);
                }
                return;
            }

            EditorGUILayout.LabelField(_selected.GetType().FullName, EditorStyles.boldLabel);
            if (_selected is EcsEntity entity)
            {
                if (entity.IsDisposed) return;
                EditorGUILayout.LabelField("所属节点", entity.EcsNode.EcsTypeId.ToString());
                EditorGUILayout.LabelField("实体 ID", entity.Id.ToString());
                EditorGUILayout.LabelField("实例 ID", entity.InstanceId.ToString());
                EditorGUILayout.LabelField("子实体 / 组件", $"{entity.Id2Children.Count} / {entity.Components.Count}");
                if (entity is EcsNode node)
                {
                    EditorGUILayout.LabelField("Update 系统", CountSystems(node.AllUpdateSystems).ToString());
                    EditorGUILayout.LabelField("FixedUpdate 系统", CountSystems(node.AllFixedUpdateSystems).ToString());
                    EditorGUILayout.LabelField("待加入 / 移出轮询", $"{node.AddEntities.Count} / {node.RemoveEntities.Count}");
                }
            }
            if (_selected is EcsComponent component)
            {
                if (component.Entity == null) return;
                EditorGUILayout.LabelField("所属实体", $"{component.Entity.GetType().Name}  #{component.Entity.Id}");
            }
            if (_selected is IEcsSystem systemInfo)
            {
                EditorGUILayout.LabelField("目标实体", systemInfo.EntityType.Name);
                if (systemInfo is IEcsComponentSystem cs) EditorGUILayout.LabelField("目标组件", cs.ComponentType.Name);
                foreach (var owner in _nodes)
                {
                    if (!owner.AllSystems.TryGetValue(systemInfo.GetType(), out var system) ||
                        !ReferenceEquals(system, systemInfo)) continue;
                    EditorGUILayout.LabelField("Update 调用", FrameCalls(owner.AllUpdateSystems, systemInfo));
                    EditorGUILayout.LabelField("FixedUpdate 调用", FrameCalls(owner.AllFixedUpdateSystems, systemInfo));
                    break;
                }
            }
            if (_inspector == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("运行时字段 · 只读", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                _inspector.BeginDraw(false);
                try
                {
                    // 排除实体树的内部引用和方法按钮，避免递归绘制父子关系。
                    foreach (var property in _inspector.RootProperty.Children)
                    {
                        var member = property.Info.GetMemberInfo();
                        if (member is System.Reflection.FieldInfo && member.DeclaringType != typeof(EcsEntity))
                            property.Draw();
                    }
                }
                finally
                {
                    _inspector.EndDraw();
                }
            }
        }

        private static string FrameCalls(Dictionary<System.Type, List<ECS.SystemInfo>> groups, IEcsSystem system)
        {
            if (groups.TryGetValue(system.EntityType, out var handlers))
            {
                foreach (var info in handlers)
                {
                    if (ReferenceEquals(info.System, system)) return info.FrameCalls.ToString("N0");
                }
            }
            return "未注册";
        }

        private static int CountSystems(Dictionary<System.Type, List<ECS.SystemInfo>> groups)
        {
            int count = 0;
            foreach (var handlers in groups.Values) count += handlers.Count;
            return count;
        }
    }
}
#endif

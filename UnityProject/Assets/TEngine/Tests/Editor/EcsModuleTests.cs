using System.Collections;
using ECS;
using NUnit.Framework;
using TEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class EcsModuleTests
{
    private const string SceneKey = "TEngine.EcsModuleTests.Scene";

    public sealed class Actor : EcsEntity
    {
        public int Frames;
        public int FixedFrames;
        public int DestroyCount;
    }

    public sealed class Health : EcsComponent<Actor>
    {
        public int Value;
    }

    public sealed class ActorSystem : AEntitySystem<Actor>, IUpdate<Actor>, IFixedUpdate<Actor>, IDestroy<Actor>
    {
        public void Update(Actor entity) => entity.Frames++;
        public void FixedUpdate(Actor entity) => entity.FixedFrames++;
        public void Destroy(Actor entity) => entity.DestroyCount++;
    }

    public sealed class HealthSystem : AComponentSystem<Actor, Health>, IAwake<Actor, Health>, IOnChange<Actor, Health>
    {
        public int Changes;
        public void Awake(Actor entity, Health component) => component.Value = 10;
        public void OnChange(Actor entity, Health component) => Changes++;
    }

    public struct Ping : ECS.IEvent
    {
    }

    public sealed class NodeSystem : AEntitySystem<EcsNode>, IEventHandle<Ping>, IDestroy<EcsNode>
    {
        public int Pings;
        public int DestroyCount;
        public void OnHandleEvent(EcsNode node, Ping message) => Pings++;
        public void Destroy(EcsNode node) => DestroyCount++;
    }

    public sealed class FailedInitSystem : AEntitySystem<EcsNode>, IInit<EcsNode>
    {
        void IInit<EcsNode>.Init(EcsNode node) => throw new System.InvalidOperationException("Init failed");
    }

    public sealed class RemoveOnPing : AEntitySystem<EcsNode>, IEventHandle<Ping>
    {
        public void OnHandleEvent(EcsNode node, Ping message) => EcsObject.Destroy(node);
    }

    private static void VerifyRollbackAndRemovalDuringDispatch(IEcsModule ecs)
    {
        var error = Assert.Throws<System.Reflection.TargetInvocationException>(
            () => ecs.CreateNode(1, typeof(FailedInitSystem)));
        Assert.IsInstanceOf<System.InvalidOperationException>(error.InnerException);
        Assert.IsNull(ecs.GetNode(1));
        var removed = ecs.CreateNode(1, typeof(RemoveOnPing), typeof(NodeSystem));
        var later = removed.GetSystem<NodeSystem>();
        var remaining = ecs.CreateNode(2, typeof(NodeSystem));
        ecs.Send(new Ping());
        Assert.IsTrue(removed.IsDisposed);
        Assert.AreEqual(0, later.Pings, "节点已销毁，不应再通知同节点的后续系统");
        Assert.IsNull(ecs.GetNode(1));
        Assert.AreEqual(1, remaining.GetSystem<NodeSystem>().Pings);
        ecs.DestroyNode(2);
    }

#if ODIN_INSPECTOR
    [UnityTest]
    public IEnumerator DebuggerTracksLiveObjectsWithoutCreatingModules()
    {
        SpriteTestSceneState.Capture(SceneKey);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        try
        {
            yield return new EnterPlayMode();
            VerifyDebugger();
            yield return new ExitPlayMode();
        }
        finally
        {
            if (!EditorApplication.isPlaying) SpriteTestSceneState.Restore(SceneKey);
        }
    }

    private static void VerifyDebugger()
    {
        // 通过窗口类型名访问 Editor 工具，避免测试程序集强制引用可选的 Odin DLL。
        var type = System.Type.GetType("TEngine.Editor.EcsDebuggerWindow, TEngine.Editor", true);
        var window = ScriptableObject.CreateInstance(type);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var refresh = type.GetMethod("Refresh", flags);
        var menu = type.GetField("_menu", flags);
        var selected = type.GetField("_selected", flags);
        var inspector = type.GetField("_inspector", flags);
        Assert.IsFalse(ModuleSystem.TryGetModule<IEcsModule>(out _));
        try
        {
            refresh.Invoke(window, null);
            Assert.IsFalse(ModuleSystem.TryGetModule<IEcsModule>(out _));
            var ecs = GameModule.Ecs;
            var node = ecs.CreateNode(123, typeof(ActorSystem), typeof(HealthSystem));
            var actor = node.AddChild<Actor>();
            var child = actor.AddChild<Actor>();
            var health = child.AddComponent<Health>();
            refresh.Invoke(window, null);
            var tree = menu.GetValue(window);
            Assert.NotNull(tree);
            var items = (System.Collections.IEnumerable)tree.GetType().GetMethod("EnumerateTree",
                new[] { typeof(bool) }).Invoke(tree, new object[] { false });
            object componentItem = null;
            foreach (var item in items)
            {
                if (ReferenceEquals(item.GetType().GetProperty("Value").GetValue(item), health))
                    componentItem = item;
            }
            Assert.NotNull(componentItem);
            componentItem.GetType().GetMethod("Select").Invoke(componentItem, new object[] { false });
            type.GetMethod("Select", flags).Invoke(window, new object[] { health });
            var properties = inspector.GetValue(window);
            Assert.NotNull(properties);
            long version = node.StructureVersion;
            health.Value++;
            refresh.Invoke(window, null);
            Assert.AreEqual(version, node.StructureVersion);
            Assert.AreSame(tree, menu.GetValue(window), "字段变化不应重建整棵树");
            properties.GetType().GetMethod("UpdateTree").Invoke(properties, null);
            var field = properties.GetType().GetMethod("GetPropertyAtPath", new[] { typeof(string) })
                .Invoke(properties, new object[] { nameof(Health.Value) });
            Assert.NotNull(field, "Odin 必须能读取组件业务字段");
            var entry = field.GetType().GetProperty("ValueEntry").GetValue(field);
            var entryType = tree.GetType().Assembly.GetType("Sirenix.OdinInspector.Editor.IPropertyValueEntry");
            Assert.AreEqual(health.Value, entryType.GetProperty("WeakSmartValue").GetValue(entry));
            child.RemoveComponent<Health>();
            Assert.Greater(node.StructureVersion, version);
            refresh.Invoke(window, null);
            Assert.AreNotSame(health, selected.GetValue(window));
            Assert.IsNull(inspector.GetValue(window));
            ecs.DestroyNode(123);
            var replacement = ecs.CreateNode(123);
            refresh.Invoke(window, null);
            Assert.AreSame(replacement, selected.GetValue(window));
            ecs.DestroyNode(123);
            refresh.Invoke(window, null);
            Assert.IsNull(menu.GetValue(window));
        }
        finally
        {
            Object.DestroyImmediate(window);
            GameModule.Shutdown();
            ModuleSystem.Shutdown();
        }
    }
#endif

    [UnityTest]
    public IEnumerator FrameworkDrivesNodesAndReleasesThemOnShutdown()
    {
        SpriteTestSceneState.Capture(SceneKey);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        try
        {
            yield return new EnterPlayMode();
            var root = new GameObject("EcsTestRoot").AddComponent<RootModule>();
            var ecs = GameModule.Ecs;
            Assert.AreSame(ModuleSystem.GetModule<IEcsModule>(), ecs);
            VerifyRollbackAndRemovalDuringDispatch(ecs);
            var node = ecs.CreateNode(1, typeof(NodeSystem), typeof(ActorSystem), typeof(HealthSystem));
            Assert.Throws<GameFrameworkException>(() => GameModule.Ecs.CreateNode(1));
            var other = ecs.CreateNode(2, typeof(NodeSystem));
            var events = node.GetSystem<NodeSystem>();
            var actor = node.AddChild<Actor>();
            var child = actor.AddChild<Actor>();
            var health = child.AddComponent<Health>();
            Assert.AreSame(child, health.Entity);
            Assert.AreEqual(10, health.Value);
            child.Change<Health>(value => value.Value--);
            Assert.AreEqual(1, node.GetSystem<HealthSystem>().Changes);
            ecs.Send(new Ping());
            Assert.AreEqual(1, events.Pings);

            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.Greater(actor.Frames, 0);
            Assert.Greater(child.FixedFrames, 0);
            Assert.AreEqual(actor.Frames + child.Frames, node.AllUpdateSystems[typeof(Actor)][0].FrameCalls);
            Assert.AreEqual(actor.FixedFrames + child.FixedFrames, node.AllFixedUpdateSystems[typeof(Actor)][0].FrameCalls);
            Assert.IsTrue(ecs.DestroyNode(1));
            Assert.IsFalse(ecs.DestroyNode(1));
            Assert.IsNull(ecs.GetNode(1));
            Assert.IsNull(health.Entity);
            Assert.IsEmpty(node.AllEntities);
            Assert.AreEqual(1, actor.DestroyCount);
            Assert.AreEqual(1, child.DestroyCount);
            Assert.AreEqual(1, events.DestroyCount);
            ecs.Send(new Ping());
            Assert.AreEqual(1, events.Pings);
            Assert.AreEqual(2, other.GetSystem<NodeSystem>().Pings);
            EcsNode.TraceBroadcasts = true;
            try
            {
                for (int i = 0; i < 40; i++) ecs.Send(new Ping());
                Assert.AreEqual(42, other.BroadcastCount);
                Assert.AreEqual(32, other.RecentBroadcasts.Count);
                long expected = 11;
                foreach (var message in other.RecentBroadcasts)
                {
                    Assert.AreEqual(expected++, message.Index);
                    Assert.AreEqual(typeof(Ping), message.Message);
                }
            }
            finally
            {
                EcsNode.TraceBroadcasts = false;
            }
            var replacement = ecs.CreateNode(1);
            GameModule.Shutdown();
            ModuleSystem.Shutdown();
            Assert.IsTrue(other.IsDisposed);
            Assert.IsTrue(replacement.IsDisposed);
            Object.Destroy(root.gameObject);
            yield return new ExitPlayMode();
        }
        finally
        {
            if (!EditorApplication.isPlaying)
            {
                SpriteTestSceneState.Restore(SceneKey);
            }
        }
    }
}

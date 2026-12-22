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
        var removed = ecs.CreateNode(1, typeof(RemoveOnPing));
        var remaining = ecs.CreateNode(2, typeof(NodeSystem));
        ecs.Send(new Ping());
        Assert.IsTrue(removed.IsDisposed);
        Assert.IsNull(ecs.GetNode(1));
        Assert.AreEqual(1, remaining.GetSystem<NodeSystem>().Pings);
        ecs.DestroyNode(2);
    }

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

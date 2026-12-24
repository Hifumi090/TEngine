using System;
using System.Reflection;
using ECS;
using NUnit.Framework;

public sealed class EcsStabilityTests
{
    public sealed class Actor : EcsEntity
    {
        public int Updates;
        public int FixedUpdates;
        public int Destroyed;
    }

    public sealed class Health : EcsComponent { }
    public sealed class Marker : EcsComponent { }

    public sealed class Frames : AEntitySystem<Actor>, IUpdate<Actor>, IFixedUpdate<Actor>, IDestroy<Actor>
    {
        public void Update(Actor actor) => actor.Updates++;
        public void FixedUpdate(Actor actor) => actor.FixedUpdates++;
        public void Destroy(Actor actor) => actor.Destroyed++;
    }

    public sealed class BadDestroy : AComponentSystem<Actor, Health>, IDestroy<Actor, Health>
    {
        public void Destroy(Actor actor, Health component) => throw new InvalidOperationException("cleanup");
    }

    public sealed class Observer : AEntitySystem<Actor>, IAwake<Actor>, IAfterInit<Actor>
    {
        public int Calls;
        public void Awake(Actor actor) => Calls++;
        public void AfterInit(Actor actor) => Calls++;
    }

    public sealed class RemoveInInit : AComponentSystem<Actor, Health>, IInit<Actor, Health>
    {
        public void Init(Actor actor, Health component) => EcsObject.Destroy(actor);
    }

    private static EcsNode Create(params Type[] systems)
    {
        var node = new EcsNode(42);
        node.Id = node.NewEntityId();
        node.RegisterDrives(typeof(IDrive).Assembly.GetTypes());
        node.RegisterSystems(systems);
        node.Init();
        return node;
    }

    [Test]
    public void ThrowingComponentCannotStrandSiblingsOrEntityIndexes()
    {
        var node = Create(typeof(BadDestroy), typeof(Frames));
        var actor = node.AddChild<Actor>(123);
        var first = actor.AddChild<Actor>();
        var health = first.AddComponent<Health>();
        var marker = first.AddComponent<Marker>();
        var second = actor.AddChild<Actor>();
        node.DriveEntityUpdate();
        var error = Assert.Throws<TargetInvocationException>(() => EcsObject.Destroy(actor));
        Assert.AreEqual("cleanup", error.GetBaseException().Message);
        EcsObject.Destroy(actor);
        Assert.AreEqual(1, actor.Destroyed);
        Assert.AreEqual(1, first.Destroyed);
        Assert.AreEqual(1, second.Destroyed);
        Assert.IsNull(health.Entity);
        Assert.IsNull(marker.Entity);
        Assert.IsEmpty(node.AllEntities);
        Assert.IsEmpty(node.Id2Children);
        Assert.IsEmpty(node.Type2Entities[typeof(Actor)]);
        var replacement = node.AddChild<Actor>(123);
        node.DriveEntityUpdate();
        CollectionAssert.AreEqual(new[] { replacement }, node.UpdateEntities[typeof(Actor)]);
    }

    [Test]
    public void RollbackPreservesCreationAndCleanupErrors()
    {
        var node = Create(typeof(BadDestroy));
        var errors = Assert.Throws<AggregateException>(() => node.AddChild<Actor>(actor =>
        {
            actor.AddComponent<Health>();
            throw new InvalidOperationException("creation");
        }));
        Assert.AreEqual("creation", errors.InnerExceptions[0].Message);
        Assert.AreEqual("cleanup", errors.InnerExceptions[1].GetBaseException().Message);
        Assert.IsEmpty(node.AllEntities);
    }

    [Test]
    public void DestructionInterruptsAwakeAndInit()
    {
        var node = Create(typeof(Observer), typeof(RemoveInInit));
        Assert.Throws<ObjectDisposedException>(() => node.AddChild<Actor>(EcsObject.Destroy));
        Assert.AreEqual(0, node.GetSystem<Observer>().Calls);
        var actor = node.AddChild<Actor>();
        Assert.Throws<ObjectDisposedException>(() => actor.AddComponent<Marker>(EcsObject.Destroy));
        actor.AddComponent<Health>();
        actor.AddComponent<Marker>();
        actor.Init();
        Assert.IsTrue(actor.IsDisposed);
        Assert.AreEqual(1, node.GetSystem<Observer>().Calls);
        Assert.IsEmpty(node.AllEntities);
    }

    [Test]
    public void DisabledEntitiesAndNodesPauseBothFrameDrivers()
    {
        var node = Create(typeof(Frames));
        var actor = node.AddChild<Actor>();
        node.DriveEntityFixedUpdate();
        node.DriveEntityUpdate();
        actor.Enable = false;
        var health = actor.AddComponent<Health>();
        Assert.IsFalse(health.Enable);
        node.DriveEntityFixedUpdate();
        node.DriveEntityUpdate();
        actor.Enable = true;
        Assert.IsTrue(health.Enable);
        node.Enable = false;
        node.DriveEntityFixedUpdate();
        node.DriveEntityUpdate();
        node.Enable = true;
        node.DriveEntityFixedUpdate();
        node.DriveEntityUpdate();
        Assert.AreEqual(2, actor.Updates);
        Assert.AreEqual(2, actor.FixedUpdates);
    }

    [Test]
    public void RecreatingSameNodeDoesNotReuseGeneratedIdsOrInstanceIds()
    {
        var node = Create();
        var actor = node.AddChild<Actor>();
        var oldInstance = actor.InstanceId;
        var oldRoot = node.InstanceId;
        var state = actor.EntityState;
        EcsObject.Destroy(node);
        var next = Create();
        var other = next.AddChild<Actor>();
        Assert.AreNotEqual(node.Id, next.Id);
        Assert.AreNotEqual(actor.Id, other.Id);
        Assert.AreNotEqual(oldRoot, next.InstanceId);
        Assert.AreNotEqual(oldInstance, next.AddChild<Actor>(actor.Id).InstanceId);
        Assert.IsNull((EcsEntity)state);
    }

    [Test]
    public void ProfilingCountsOnlySampledLiveCallbacks()
    {
        var node = Create(typeof(Frames));
        var first = node.AddChild<Actor>();
        node.AddChild<Actor>();
        var info = node.AllUpdateSystems[typeof(Actor)][0];
        bool previous = ECS.SystemInfo.ProfileFrames;
        try
        {
            ECS.SystemInfo.ProfileFrames = false;
            node.DriveEntityUpdate();
            first.Enable = false;
            ECS.SystemInfo.ProfileFrames = true;
            node.DriveEntityUpdate();
            Assert.AreEqual(3, info.FrameCalls);
            Assert.AreEqual(1, info.ProfiledCalls);
            Assert.AreEqual(info.TotalTicks, info.PeakTicks);
        }
        finally
        {
            ECS.SystemInfo.ProfileFrames = previous;
        }
    }

    [Test]
    public void ReregistrationReindexesLiveEntitiesWithoutDuplicates()
    {
        var node = Create();
        var first = node.AddChild<Actor>();
        node.RegisterSystems(new[] { typeof(Frames) });
        node.DriveEntityFixedUpdate();
        Assert.AreEqual(1, first.FixedUpdates);
        var second = node.AddChild<Actor>();
        var third = node.AddChild<Actor>();
        EcsObject.Destroy(first);
        node.RegisterSystems(new[] { typeof(Frames) });
        node.DriveEntityUpdate();
        CollectionAssert.AreEqual(new[] { second, third }, node.UpdateEntities[typeof(Actor)]);
        node.RegisterSystems(Array.Empty<Type>());
        node.DriveEntityUpdate();
        Assert.IsEmpty(node.UpdateEntities);
        Assert.AreEqual(1, second.Updates);
        Assert.AreEqual(1, third.Updates);
        Assert.AreEqual(0, first.Updates);
    }
}

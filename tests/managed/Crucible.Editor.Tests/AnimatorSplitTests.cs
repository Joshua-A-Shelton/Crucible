using Crucible.Animation;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render2D;

namespace Crucible.Editor.Tests;

// An animator's pose and what plays it (ADR 0162): a ClipAnimationSource or a
// StateMachineAnimationSource beside it, each requiring it; both is warned about.
[NotInParallel("text")]
public class AnimatorSplitTests
{
    private sealed class Rig : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "crucible-animator-" + Guid.NewGuid().ToString("N"));
        public readonly World World = new();
        public readonly Shell Shell;

        public Rig()
        {
            Directory.CreateDirectory(_folder);
            Shell = new Shell(new FrameContext { World = World }, Path.Combine(_folder, "editor.json"));
        }

        public void Dispose()
        {
            Shell.Shutdown();
            World.Dispose();
            Directory.Delete(_folder, true);
        }
    }

    [Test]
    public async Task ASourceAddsItsAnimator()
    {
        using Rig rig = new();
        Entity hero = rig.Shell.CreateEmpty(Entity.Null);
        rig.Shell.AddComponent(hero, typeof(ClipAnimationSource2D).FullName!);
        await Assert.That(rig.World.Has(hero, Components.Of<SpriteAnimator>())).IsTrue();
        Entity walker = rig.Shell.CreateEmpty(Entity.Null);
        rig.Shell.AddComponent(walker, typeof(StateMachineAnimationSource).FullName!);
        await Assert.That(rig.World.Has(walker, Components.Of<Animator>())).IsTrue();
        await Assert.That(rig.World.Read<Animator>(walker).Speed).IsEqualTo(1f);
        await Assert.That(rig.Shell.WarningsOf(walker, typeof(Animator)).Count).IsEqualTo(0);
    }

    [Test]
    public async Task AnAnimatorWithBothSourcesIsWarned()
    {
        using Rig rig = new();
        Entity walker = rig.Shell.CreateEmpty(Entity.Null);
        rig.Shell.AddComponent(walker, typeof(ClipAnimationSource).FullName!);
        rig.Shell.AddComponent(walker, typeof(StateMachineAnimationSource).FullName!);
        await Assert.That(string.Join(",", rig.Shell.WarningsOf(walker, typeof(Animator))))
            .IsEqualTo("Has a ClipAnimationSource and a StateMachineAnimationSource; the state machine plays");
        Entity hero = rig.Shell.CreateEmpty(Entity.Null);
        rig.Shell.AddComponent(hero, typeof(ClipAnimationSource2D).FullName!);
        rig.Shell.AddComponent(hero, typeof(StateMachineAnimationSource2D).FullName!);
        await Assert.That(string.Join(",", rig.Shell.WarningsOf(hero, typeof(SpriteAnimator))))
            .IsEqualTo("Has a ClipAnimationSource2D and a StateMachineAnimationSource2D; the state machine plays");
    }
}

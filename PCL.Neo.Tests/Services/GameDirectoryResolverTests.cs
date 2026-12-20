using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PCL.Neo.Services;

namespace PCL.Neo.Tests.Services;

/// <summary>
/// 游戏目录三种布局的回归测试：官方 versions/、多实例清单、以及两者混合。
/// 用户实测「改到自己的文件夹就文件不完整」就是旧实现只认第一种导致的。
/// </summary>
[TestFixture]
public class GameDirectoryResolverTests
{
    private string _root = "";

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "o4-layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch { /* 临时目录清理失败不影响断言 */ }
    }

    private string MakeOfficial(string id, bool json = true, bool jar = true, bool isolated = false)
    {
        var dir = Path.Combine(_root, "versions", id);
        Directory.CreateDirectory(dir);
        if (json) File.WriteAllText(Path.Combine(dir, id + ".json"), $"{{\"id\":\"{id}\"}}");
        if (jar) File.WriteAllText(Path.Combine(dir, id + ".jar"), "jar");
        if (isolated) Directory.CreateDirectory(Path.Combine(dir, "mods"));
        return dir;
    }

    private string MakeMultiInstance(string name, bool manifest = true)
    {
        var dir = Path.Combine(_root, name);
        var mc = Path.Combine(dir, ".minecraft");
        Directory.CreateDirectory(Path.Combine(mc, "mods"));
        if (manifest) File.WriteAllText(Path.Combine(dir, "mmc-pack.json"), "{\"formatVersion\":1}");
        return dir;
    }

    [Test]
    public void OfficialLayout_SharedRoot_IsRecognized()
    {
        MakeOfficial("1.20.1");
        var s = GameDirectoryResolver.Resolve(_root);

        Assert.Multiple(() =>
        {
            Assert.That(s.Layout, Is.EqualTo(GameDirectoryLayout.Official));
            Assert.That(s.Instances, Has.Count.EqualTo(1));
            Assert.That(s.Instances[0].Id, Is.EqualTo("1.20.1"));
            Assert.That(s.Instances[0].Ready, Is.True);
            Assert.That(s.Instances[0].Root, Is.EqualTo(_root));
            Assert.That(s.Instances[0].GameDir, Is.EqualTo(_root));
            Assert.That(s.ModsDirectoryFor("1.20.1"), Is.EqualTo(Path.Combine(_root, "mods")));
        });
    }

    [Test]
    public void OfficialLayout_MissingJar_IsNotReady()
    {
        MakeOfficial("1.21", json: true, jar: false);
        var s = GameDirectoryResolver.Resolve(_root);

        Assert.That(s.Instances, Has.Count.EqualTo(1));
        Assert.That(s.Instances[0].Ready, Is.False);
    }

    [Test]
    public void OfficialLayout_VersionIsolation_UsesInstanceGameDir()
    {
        var dir = MakeOfficial("Fabric-1.20", isolated: true);
        var s = GameDirectoryResolver.Resolve(_root);
        var i = s.Instances.Single();

        Assert.Multiple(() =>
        {
            Assert.That(i.GameDir, Is.EqualTo(dir));
            Assert.That(i.ModsDir, Is.EqualTo(Path.Combine(dir, "mods")));
            Assert.That(i.LayoutLabel, Does.Contain("版本隔离"));
            Assert.That(s.ModsDirectoryFor(i.Id), Is.EqualTo(Path.Combine(dir, "mods")));
        });
    }

    [Test]
    public void MultiInstanceLayout_UsesInnerMinecraft()
    {
        var dir = MakeMultiInstance("MyPack");
        var s = GameDirectoryResolver.Resolve(_root);
        var i = s.Instances.Single();

        Assert.Multiple(() =>
        {
            Assert.That(s.Layout, Is.EqualTo(GameDirectoryLayout.MultiInstance));
            Assert.That(i.Id, Is.EqualTo("MyPack"));
            Assert.That(i.Root, Is.EqualTo(_root), "共享层留在外层，不随实例走");
            Assert.That(i.GameDir, Is.EqualTo(Path.Combine(dir, ".minecraft")));
            Assert.That(i.DeleteTarget, Is.EqualTo(dir));
            Assert.That(i.Ready, Is.True);
        });
    }

    [Test]
    public void MixedLayout_MergesBothKinds()
    {
        MakeOfficial("1.20.1");
        MakeMultiInstance("MyPack");
        var s = GameDirectoryResolver.Resolve(_root);

        Assert.Multiple(() =>
        {
            Assert.That(s.Layout, Is.EqualTo(GameDirectoryLayout.Mixed));
            Assert.That(s.Instances, Has.Count.EqualTo(2));
            Assert.That(s.Instances.Select(i => i.Id), Is.EquivalentTo(new[] { "1.20.1", "MyPack" }));
            Assert.That(s.Description, Does.Contain("混合布局"));
        });
    }

    [Test]
    public void InstanceCfgNameOverridesFolderName()
    {
        var dir = Path.Combine(_root, "folder-name");
        Directory.CreateDirectory(Path.Combine(dir, ".minecraft"));
        File.WriteAllText(Path.Combine(dir, "instance.cfg"), "name=好看的实例名\n");

        var s = GameDirectoryResolver.Resolve(_root);
        Assert.That(s.Instances.Single().Id, Is.EqualTo("好看的实例名"));
    }

    [Test]
    public void MissingDirectory_IsReportedNotCrashed()
    {
        var s = GameDirectoryResolver.Resolve(Path.Combine(_root, "nope"));
        Assert.Multiple(() =>
        {
            Assert.That(s.Layout, Is.EqualTo(GameDirectoryLayout.Missing));
            Assert.That(s.Instances, Is.Empty);
        });
    }

    [Test]
    public void EmptyDirectory_ExplainsBothLayouts()
    {
        var s = GameDirectoryResolver.Resolve(_root);
        Assert.Multiple(() =>
        {
            Assert.That(s.Layout, Is.EqualTo(GameDirectoryLayout.Empty));
            Assert.That(s.Description, Does.Contain("mmc-pack.json"));
        });
    }

    [Test]
    public void InstancesFolder_KeepsSharedRootOutside()
    {
        var inst = Path.Combine(_root, "instances", "MyPack");
        Directory.CreateDirectory(Path.Combine(inst, ".minecraft", "mods"));
        File.WriteAllText(Path.Combine(inst, "mmc-pack.json"), "{\"formatVersion\":1}");
        Directory.CreateDirectory(Path.Combine(_root, "libraries"));
        Directory.CreateDirectory(Path.Combine(_root, "assets"));

        var s = GameDirectoryResolver.Resolve(_root);
        var i = s.Instances.Single();

        Assert.Multiple(() =>
        {
            Assert.That(i.Id, Is.EqualTo("MyPack"));
            Assert.That(i.Root, Is.EqualTo(_root));
            Assert.That(i.GameDir, Is.EqualTo(Path.Combine(inst, ".minecraft")));
            Assert.That(i.ModsDir, Is.EqualTo(Path.Combine(inst, ".minecraft", "mods")));
        });
    }

    [Test]
    public void SelectingInstanceFolder_WalksUpToLauncherRoot()
    {
        var inst = Path.Combine(_root, "instances", "MyPack");
        Directory.CreateDirectory(Path.Combine(inst, ".minecraft", "mods"));
        File.WriteAllText(Path.Combine(inst, "instance.cfg"), "name=MyPack\n");
        Directory.CreateDirectory(Path.Combine(_root, "versions"));

        var s = GameDirectoryResolver.Resolve(inst);
        var i = s.Instances.Single(x => x.Id == "MyPack");

        Assert.Multiple(() =>
        {
            Assert.That(s.SharedRoot, Is.EqualTo(_root));
            Assert.That(i.Root, Is.EqualTo(_root));
            Assert.That(i.GameDir, Is.EqualTo(Path.Combine(inst, ".minecraft")));
        });
    }

    [Test]
    public void ForgeVersionJson_IsNotLabelledVanilla()
    {
        var dir = MakeOfficial("1.20.1");
        File.WriteAllText(Path.Combine(dir, "1.20.1.json"),
            "{\"id\":\"1.20.1\",\"mainClass\":\"cpw.mods.bootstraplauncher.BootstrapLauncher\"," +
            "\"libraries\":[{\"name\":\"net.minecraftforge:forge:1.20.1-47.2.0\"}]}");
        Assert.That(GameDirectoryResolver.Resolve(_root).Instances.Single().Kind, Is.EqualTo("Forge"));
    }

    [Test]
    public void FabricVersionJson_IsNotLabelledVanilla()
    {
        var dir = MakeOfficial("1.20.1");
        File.WriteAllText(Path.Combine(dir, "1.20.1.json"),
            "{\"id\":\"1.20.1\",\"mainClass\":\"net.fabricmc.loader.impl.launch.knot.KnotClient\"," +
            "\"libraries\":[{\"name\":\"net.fabricmc:fabric-loader:0.15.7\"}]}");
        Assert.That(GameDirectoryResolver.Resolve(_root).Instances.Single().Kind, Is.EqualTo("Fabric"));
    }
}

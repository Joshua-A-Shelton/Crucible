using System.Buffers.Binary;
using System.Text;
using Crucible.Assets;

namespace Crucible.Editor.Tests;

// macOS packages (ADR 0181), as far as they're made without a Mac: the app
// bundle's name and where its files go, its bundle identifier, Info.plist,
// the ICNS icon, and which files are code to sign. Signing itself, and the
// bundle running, are package_game's on a Mac.
public class AppBundleTests
{
    [Test]
    public async Task TheBundleIsTheProjectsNameAndHoldsThePackageInContentsResources()
    {
        string folder = Path.Combine(Path.GetTempPath(), "crucible-app-bundle-" + Guid.NewGuid().ToString("N"));
        try
        {
            // As typed, spaces and all: the executable is the one with them taken out.
            Project project = Project.Create(Path.Combine(folder, "project"), "My Game! 2");
            await Assert.That(project.AppBundleName).IsEqualTo("My Game! 2.app");

            string package = Path.Combine(folder, "package");
            await Assert.That(Project.PackageRoot(package, PackagePlatform.Linux)).IsEqualTo(package);
            await Assert.That(Project.PackageRoot(package, PackagePlatform.Windows)).IsEqualTo(package);
            await Assert.That(Project.PackageRoot(package, PackagePlatform.MacOS, "Walker.app"))
                .IsEqualTo(Path.Combine(package, "Walker.app", "Contents", "Resources"));
            // The executable is apart from them there: macOS takes every file in Contents/MacOS for code.
            await Assert.That(Project.PackageExecutable(package, PackagePlatform.MacOS, "Walker", "Walker.app"))
                .IsEqualTo(Path.Combine(package, "Walker.app", "Contents", "MacOS", "Walker"));
            await Assert.That(Project.PackageExecutable(package, PackagePlatform.Linux, "Walker")).IsEqualTo(Path.Combine(package, "Walker"));
            await Assert.That(Project.PackageExecutable(package, PackagePlatform.Windows, "Walker")).IsEqualTo(Path.Combine(package, "Walker.exe"));
            // A package already made is found by its bundle, whatever it's called.
            Directory.CreateDirectory(Path.Combine(package, "Old Name.app", "Contents", "MacOS"));
            await Assert.That(Project.PackageRoot(package, PackagePlatform.MacOS))
                .IsEqualTo(Path.Combine(package, "Old Name.app", "Contents", "Resources"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task ABundleIdentifierIsReverseDnsOrEmpty()
    {
        await Assert.That(Packager.BundleIdentifierProblem("")).IsNull();
        await Assert.That(Packager.BundleIdentifierProblem("com.studio.my-game2")).IsNull();
        await Assert.That(Packager.BundleIdentifierProblem("com.studio.my_game")).IsNotNull();
        await Assert.That(Packager.BundleIdentifierProblem("com..game")).IsNotNull();
        await Assert.That(Packager.BundleIdentifierProblem("com.studio.")).IsNotNull();
        await Assert.That(Packager.BundleIdentifierProblem("com.stüdio.game")).IsNotNull();
        await Assert.That(Packager.DefaultBundleIdentifier("My_Game")).IsEqualTo("com.example.My-Game");
        await Assert.That(Packager.BundleIdentifierProblem(Packager.DefaultBundleIdentifier("My_Game"))).IsNull();
    }

    [Test]
    public async Task InfoPlistNamesTheExecutableIdentifierAndIconEscaped()
    {
        string plist = Packager.InfoPlist("Walker", "com.example.Walker", "Walk & <Run>", "1.2.0", "public.app-category.games");
        System.Xml.XmlDocument document = new() { XmlResolver = null };
        using (System.Xml.XmlReader reader = System.Xml.XmlReader.Create(new StringReader(plist),
                   new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore }))
        {
            document.Load(reader);
        }
        Dictionary<string, string> values = [];
        System.Xml.XmlNodeList keys = document.SelectNodes("/plist/dict/key")!;
        foreach (System.Xml.XmlNode key in keys)
        {
            values[key.InnerText] = key.NextSibling!.Name == "string" ? key.NextSibling.InnerText : key.NextSibling.Name;
        }
        await Assert.That(values["CFBundleExecutable"]).IsEqualTo("Walker");
        await Assert.That(values["CFBundleIdentifier"]).IsEqualTo("com.example.Walker");
        await Assert.That(values["CFBundleName"]).IsEqualTo("Walk & <Run>");
        await Assert.That(values["CFBundleShortVersionString"]).IsEqualTo("1.2.0");
        await Assert.That(values["CFBundleIconFile"]).IsEqualTo("AppIcon");
        await Assert.That(values["CFBundlePackageType"]).IsEqualTo("APPL");
        await Assert.That(values["LSMinimumSystemVersion"]).IsEqualTo("26.0");
        await Assert.That(values["NSHighResolutionCapable"]).IsEqualTo("true");
    }

    [Test]
    public async Task AnIcnsListsEachTypeWithItsPng()
    {
        byte[] small = IconFiles.Png(new byte[16 * 16 * 4], 16, 16), large = IconFiles.Png(new byte[128 * 128 * 4], 128, 128);
        byte[] icns = IconFiles.Icns([("icp4", small), ("ic07", large)]);
        await Assert.That(Encoding.ASCII.GetString(icns, 0, 4)).IsEqualTo("icns");
        await Assert.That(BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(4))).IsEqualTo(icns.Length);
        await Assert.That(Encoding.ASCII.GetString(icns, 8, 4)).IsEqualTo("icp4");
        int first = BinaryPrimitives.ReadInt32BigEndian(icns.AsSpan(12));
        await Assert.That(first).IsEqualTo(8 + small.Length);
        await Assert.That(icns[16..(8 + first)].SequenceEqual(small)).IsTrue();
        await Assert.That(Encoding.ASCII.GetString(icns, 8 + first, 4)).IsEqualTo("ic07");
        await Assert.That(icns[(16 + first)..].SequenceEqual(large)).IsTrue();
    }

    [Test]
    public async Task TheEditorsIcnsHoldsEverySizeUpTo1024()
    {
        string? repository = FindUp("src/native/launcher/icons/Crucible.icns");
        await Assert.That(repository).IsNotNull();
        byte[] bytes = File.ReadAllBytes(repository!);
        List<string> types = [];
        for (int at = 8; at < bytes.Length; at += BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at + 4)))
        {
            types.Add(Encoding.ASCII.GetString(bytes, at, 4));
        }
        await Assert.That(types.SequenceEqual(IconFiles.IcnsTypes.Select(type => type.Type))).IsTrue();
    }

    [Test]
    public async Task OnlyMachOExecutablesLibrariesAndUniversalBinariesAreSigned()
    {
        string folder = Path.Combine(Path.GetTempPath(), "crucible-macho-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string Write(string name, params uint[] words)
            {
                byte[] bytes = new byte[32];
                for (int i = 0; i < words.Length; ++i)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
                }
                string file = Path.Combine(folder, name);
                File.WriteAllBytes(file, bytes);
                return file;
            }
            const uint thin = 0xFEEDFACF, arm64 = 0x0100000C;
            await Assert.That(Packager.IsMachOCode(Write("executable", thin, arm64, 0, 2))).IsTrue();
            await Assert.That(Packager.IsMachOCode(Write("library.dylib", thin, arm64, 0, 6))).IsTrue();
            await Assert.That(Packager.IsMachOCode(Write("plugin.bundle", thin, arm64, 0, 8))).IsTrue();
            await Assert.That(Packager.IsMachOCode(Write("object.o", thin, arm64, 0, 1))).IsFalse();
            // Universal binaries' headers are big-endian: CAFEBABE, then their architecture count.
            await Assert.That(Packager.IsMachOCode(Write("universal", 0xBEBAFECA, 0x02000000))).IsTrue();
            await Assert.That(Packager.IsMachOCode(Write("Java.class", 0xBEBAFECA, 0x41000000))).IsFalse();
            await Assert.That(Packager.IsMachOCode(Write("assembly.dll", 0x00905A4D))).IsFalse();
            File.WriteAllBytes(Path.Combine(folder, "short"), [0xCF, 0xFA]);
            await Assert.That(Packager.IsMachOCode(Path.Combine(folder, "short"))).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string? FindUp(string relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}

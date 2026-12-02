using System.Buffers.Binary;
using System.IO.Compression;
using Crucible.Editor;
using Crucible.Steam;

namespace Crucible.Tests.Steam;

// The Steam plugin without Steam (ADR 0145): Steam's glyph PNGs read, and
// Steam Input's in-game actions file written from an input asset.
public class SteamTests
{
    // A PNG as an encoder writes one: IHDR, one IDAT, IEND (CRCs left out: they aren't read).
    private static byte[] Png(int width, int height, int colour, byte[][] rows)
    {
        using MemoryStream file = new();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] data)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            file.Write(length);
            file.Write(System.Text.Encoding.ASCII.GetBytes(type));
            file.Write(data);
            file.Write(new byte[4]);
        }
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = (byte)colour;
        Chunk("IHDR", header);
        using MemoryStream compressed = new();
        using (ZLibStream deflate = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            foreach (byte[] row in rows)
            {
                deflate.Write(row);
            }
        }
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }

    [Test]
    public async Task SteamsGlyphPngsAreReadWithEachRowsFilter()
    {
        // 2x3 RGBA: a row unfiltered, one Sub (each byte after the left's), one Up (each after the one above).
        byte[] png = Png(2, 3, 6,
        [
            [0, 10, 20, 30, 255, 40, 50, 60, 255],
            [1, 5, 5, 5, 255, 1, 1, 1, 0],
            [2, 1, 1, 1, 0, 2, 2, 2, 0],
        ]);
        (byte[] Pixels, int Width, int Height)? read = PngTexture.Decode(png);
        await Assert.That(read).IsNotNull();
        await Assert.That(read!.Value.Width).IsEqualTo(2);
        await Assert.That(read.Value.Height).IsEqualTo(3);
        await Assert.That(read.Value.Pixels.AsSpan().SequenceEqual((byte[])
        [
            10, 20, 30, 255, 40, 50, 60, 255,
            5, 5, 5, 255, 6, 6, 6, 255,
            6, 6, 6, 255, 8, 8, 8, 255,
        ])).IsTrue();

        // Grey: spread to RGB, opaque. Paeth and Average rows too.
        byte[] grey = Png(2, 2, 0, [[0, 100, 200], [4, 1, 1]]);
        (byte[] Pixels, int Width, int Height)? greyRead = PngTexture.Decode(grey);
        await Assert.That(greyRead!.Value.Pixels.AsSpan().SequenceEqual((byte[])[100, 100, 100, 255, 200, 200, 200, 255, 101, 101, 101, 255, 201, 201, 201, 255])).IsTrue();

        // Not a PNG, or interlaced, or 16-bit: not read.
        await Assert.That(PngTexture.Decode("not a png"u8)).IsNull();
        byte[] sixteen = Png(1, 1, 6, [[0, 0, 0, 0, 0, 0, 0, 0, 0]]);
        sixteen[8 + 8 + 8] = 16;
        await Assert.That(PngTexture.Decode(sixteen)).IsNull();
    }

    [Test]
    public async Task SteamInputsActionsFileHasEachSetAndActionByNameAndKind()
    {
        string text = SteamInputActions.Write("""
            {
              "$guid": "ab51e7c4-4a71-5bff-be99-27df32f44045",
              "Sets": [
                { "Name": "Gameplay", "Actions": [
                  { "Name": "Move", "Kind": "Vector", "Bindings": [ { "Stick": "Left" } ] },
                  { "Name": "Look", "Kind": "Vector", "Bindings": [ { "Mouse": "Motion" }, { "Stick": "Right" } ] },
                  { "Name": "Zoom", "Kind": "Axis", "Bindings": [ { "Axis": "RightTrigger" } ] },
                  { "Name": "Jump", "Bindings": [ { "Key": "Space" } ] } ] },
                { "Name": "Menu", "Enabled": false, "Actions": [ { "Name": "Back", "Bindings": [ { "Key": "Escape" } ] } ] }
              ]
            }
            """u8, "Walker");
        string expected = """
            "In Game Actions"
            {
            	"actions"
            	{
            		"Gameplay"
            		{
            			"title"		"#Set_Gameplay"
            			"StickPadGyro"
            			{
            				"Move"
            				{
            					"title"		"#Action_Move"
            					"input_mode"		"joystick_move"
            				}
            				"Look"
            				{
            					"title"		"#Action_Look"
            					"input_mode"		"absolute_mouse"
            				}
            			}
            			"AnalogTrigger"
            			{
            				"Zoom"		"#Action_Zoom"
            			}
            			"Button"
            			{
            				"Jump"		"#Action_Jump"
            			}
            		}
            		"Menu"
            		{
            			"title"		"#Set_Menu"
            			"Button"
            			{
            				"Back"		"#Action_Back"
            			}
            		}
            	}
            	"localization"
            	{
            		"english"
            		{
            			"Action_Back"		"Back"
            			"Action_Jump"		"Jump"
            			"Action_Look"		"Look"
            			"Action_Move"		"Move"
            			"Action_Zoom"		"Zoom"
            			"Set_Gameplay"		"Gameplay"
            			"Set_Menu"		"Menu"
            			"description"		"Walker's actions"
            			"title"		"Walker"
            		}
            	}
            }

            """;
        await Assert.That(text).IsEqualTo(expected);
        await Assert.That(() => SteamInputActions.Write("""{ "Sets": [ { "Name": "Bad Name", "Actions": [] } ] }"""u8, "Walker"))
            .Throws<InvalidDataException>().WithMessageContaining("Steam Input takes letters, digits, and _");
    }

    // With CRUCIBLE_STEAMWORKS_SDK naming an SDK (Valve's, unzipped), its
    // library is loaded and every function the plugin calls looked up:
    // Steam isn't started. Skipped without one, as on CI.
    [Test]
    public async Task TheSdksLibraryHasEveryFunctionThePluginCalls()
    {
        if (Environment.GetEnvironmentVariable("CRUCIBLE_STEAMWORKS_SDK") is not { Length: > 0 } sdk)
        {
            Skip.Test("CRUCIBLE_STEAMWORKS_SDK isn't set");
            return;
        }
        string folder = Path.Combine(sdk, "redistributable_bin", OperatingSystem.IsWindows() ? "win64" : "linux64");
        await Assert.That(SteamApi.Load(folder)).IsNull();
    }
}

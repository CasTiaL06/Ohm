using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// Keyboards on Beiying's "8K Wireless Receiver" (372E:106C), collection FF60/61 with 20-byte reports. Seen with the GravaStar
/// Mercury K98 Pro; the AULA HERO 68 Air comes with the same receiver.
///
/// A message is always 56 bytes: four data frames and a closing frame, and the other side confirms every frame.
///   09 66 05 part length data... sum
/// The top bits of bytes 2, 3 and 4 count the frames (values 4, 2 and 1). "length" is 0E in a data frame, 08 in our closing
/// frame, 07 in the keyboard's and 00 in a receipt; the sum covers everything after the first byte.
///
/// The battery question is 09 87 00 00 01, the answer 87 00 00 01 00 02 level flags (flag 10 = charging), or ..01 00 while the
/// keyboard has no level yet. The keyboard also reports FE 05 level flags by itself and repeats it until it is confirmed.
///
/// One reading is one exchange: 10 writes, 5 more when such a report comes in between, never above <see cref="MaxWrites"/>.
/// Every frame waits for the keyboard and none is sent twice; a sleeping keyboard gets one frame.
///
/// Format (only the format, no copied code): Wireless-Device-Battery-Monitor (GPL-3.0), src/drivers/aula.cpp; checked by a
/// Joule user on a K98 Pro (96 %, the same as in GS HUB). Not tested in Ohm.
/// </summary>
public sealed class BeiyingReceiverProvider : IStandaloneProvider
{
    private const ushort Vid = 0x372E, Pid = 0x106C;
    private const int FrameLength = 20, DataLength = 14, DataFrames = 4, KeyboardClosingLength = 7;
    internal const int MaxWrites = 16;
    private static readonly TimeSpan StepTimeout = TimeSpan.FromMilliseconds(400);

    public string Name => "Beiying 8K";

    public bool Handles(ushort vid, ushort pid) => vid == Vid && pid == Pid;

    internal static bool IsChannel(HidCollection c) =>
        c.Vid == Vid && c.Pid == Pid && c.UsagePage == 0xFF60 && c.Usage == 0x61 && c.InputLen == FrameLength && c.OutputLen == FrameLength;

    public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections) =>
        SingleChannel.Row(this, collections, Vid, Pid, "beiying:8k", L.T("Teclado (8K Wireless Receiver)", "Keyboard (8K Wireless Receiver)"),
            DeviceKind.Keyboard, IsChannel, (_, ask) => Exchange(ask));

    internal static BatteryReading Exchange(SingleChannel.Ask ask)
    {
        var question = new byte[DataFrames * DataLength];
        question[0] = 0x09;
        question[1] = 0x87;
        question[4] = 0x01;

        for (int part = 1; part <= DataFrames; part++)
        {
            var frame = Frame(part, question.AsSpan((part - 1) * DataLength, DataLength));
            if (ask(frame, r => IsReceiptFor(r, frame), StepTimeout) is null) return Silent();
        }
        var closing = new byte[8];
        closing[7] = (byte)(0xFF - Sum(question));
        var heard = ask(Frame(DataFrames + 1, closing), IsFromKeyboard, StepTimeout);

        (int Level, bool Charging)? battery = null;
        bool answered = false, inAnswer = false;
        for (int writes = DataFrames + 1; heard is not null && writes < MaxWrites; writes++)
        {
            bool closes = Length(heard) == KeyboardClosingLength;
            if (!closes && (heard[3] & 0x7F) == 1)
            {
                inAnswer = heard[5] == 0x87; // otherwise something the keyboard reports by itself; the answer follows it
                answered |= inAnswer;
                battery = ParseBattery(heard) ?? battery;
            }
            bool last = closes && inAnswer;
            heard = ask(Receipt(heard), IsFromKeyboard, last ? TimeSpan.Zero : StepTimeout);
            if (last) break;
        }

        if (battery is { } b) return BatteryReading.WithCharging(b.Level, b.Charging);
        return answered ? BatteryReading.NoData(L.T("o teclado respondeu sem o nível da bateria", "the keyboard answered without a battery level")) : Silent();
    }

    private static BatteryReading Silent() =>
        BatteryReading.NoData(L.T("o teclado não respondeu; aperte uma tecla e atualize", "the keyboard didn’t answer; press a key and refresh"));

    /// <summary>The level in the first frame of a message, or null when that message carries none.</summary>
    internal static (int Level, bool Charging)? ParseBattery(byte[] r)
    {
        int at = r[5] == 0x87 && r[10] == 0x02 ? 11 : r[5] == 0xFE && r[6] == 0x05 ? 7 : 0;
        return at > 0 && r[at] is >= 1 and <= 100 ? (r[at], (r[at + 1] & 0x10) != 0) : null;
    }

    /// <summary>A frame of ours. Every exchange starts counting at 1, so the count and the part number are the same.</summary>
    private static byte[] Frame(int part, ReadOnlySpan<byte> data)
    {
        var frame = new byte[FrameLength];
        frame[0] = 0x09;
        frame[1] = 0x66;
        frame[2] = (byte)(0x05 | (part & 4) << 5);
        frame[3] = (byte)(part | (part & 2) << 6);
        frame[4] = (byte)(data.Length | (part & 1) << 7);
        data.CopyTo(frame.AsSpan(5));
        frame[5 + data.Length] = Sum(frame.AsSpan(1, 4 + data.Length));
        return frame;
    }

    /// <summary>Confirms a frame: its header without the length, and the sum.</summary>
    private static byte[] Receipt(byte[] frame)
    {
        var receipt = new byte[FrameLength];
        frame.AsSpan(0, 4).CopyTo(receipt);
        receipt[4] = (byte)(frame[4] & 0x80);
        receipt[5] = Sum(receipt.AsSpan(1, 4));
        return receipt;
    }

    private static bool IsReceiptFor(byte[] r, byte[] frame) => r.Length >= 6 && r.AsSpan(0, 6).SequenceEqual(Receipt(frame).AsSpan(0, 6));

    private static bool IsFromKeyboard(byte[] r) =>
        r.Length >= FrameLength && r[0] == 0x09 && r[1] == 0x66
        && (Length(r) == DataLength && r[19] == Sum(r.AsSpan(1, 18)) || Length(r) == KeyboardClosingLength);

    private static int Length(byte[] frame) => frame[4] & 0x7F;

    private static byte Sum(ReadOnlySpan<byte> bytes)
    {
        byte sum = 0;
        foreach (byte b in bytes) sum += b;
        return sum;
    }
}

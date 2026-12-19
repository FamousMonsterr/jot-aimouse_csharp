using System.Collections.Frozen;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Mouse;

/// <summary>The buttons of the mouse. <see cref="Keyboard"/> stands for the buttons of the keyboard in the journal: what they
/// do is kept in the list of keyboard buttons, not in the matrix of the mouse.</summary>
public enum MouseKey { Unknown = 0, Primary = 1, Secondary = 2, Ai = 3, Side1 = 4, Side2 = 5, Keyboard = 6, Cancel = 9 }

public enum MouseGesture { Click, DoubleClick, HoldDown, HoldUp }

/// <summary>A decoded button event from the mouse (the firmware distinguishes the gesture).</summary>
public readonly record struct ButtonEvent(MouseKey Key, MouseGesture Gesture, byte Code, DateTimeOffset Time)
{
    public override string ToString() => $"{MouseProtocol.KeyName(Key)} · {Gesture} · 0x{Code:X2}";
}

public enum MouseTransport { None, Dongle, Bluetooth }

/// <summary>AiMouse M108L wire protocol (same as the macOS driver in Jot's AiMouseProtocol.swift,
/// plus the codes recorded from this unit).</summary>
public static class MouseProtocol
{
    public const ushort VendorId = 0x248A;
    public const ushort DongleProductId = 0x70AC;
    public const ushort BluetoothProductId = 0x71AC;
    public const ushort VendorUsagePage = 0xFF81;

    public const byte ReportAudio = 0xA5;
    public const byte ReportControl = 0xA6;

    public const byte CmdOpenMic = 0x62;
    public const byte CmdCloseMic = 0x63;
    public const byte CmdLedOn = 0x64;
    public const byte CmdLedOff = 0x65;

    public const int AudioSampleRate = 16000;
    public const int AudioSamplesPerFrame = 114;   // 57 bytes of nibbles

    /// <summary>Battery / DPI acknowledgements and the echo of our own commands. Never actions.</summary>
    public static readonly FrozenSet<byte> IgnoredCodes = new byte[] { 0x00, 0x10, 0x62, 0x63, 0x64, 0x65, 0x68, 0x69, 0x6A, 0x6B, 0x6C, 0x6D, 0x6E, 0x70, 0x80, 0x81, 0x82 }.ToFrozenSet();

    private static readonly FrozenDictionary<byte, (MouseKey, MouseGesture)> Codes = new Dictionary<byte, (MouseKey, MouseGesture)>
    {
        // Key 1 — voice button
        [0x33] = (MouseKey.Primary, MouseGesture.Click), [0xB0] = (MouseKey.Primary, MouseGesture.Click),
        [0x40] = (MouseKey.Primary, MouseGesture.DoubleClick),
        [0x37] = (MouseKey.Primary, MouseGesture.HoldDown), [0xB2] = (MouseKey.Primary, MouseGesture.HoldDown), [0x5A] = (MouseKey.Primary, MouseGesture.HoldDown), [0x9C] = (MouseKey.Primary, MouseGesture.HoldDown),
        [0x38] = (MouseKey.Primary, MouseGesture.HoldUp), [0xB3] = (MouseKey.Primary, MouseGesture.HoldUp), [0x9D] = (MouseKey.Primary, MouseGesture.HoldUp), [0x93] = (MouseKey.Primary, MouseGesture.HoldUp), [0x9A] = (MouseKey.Primary, MouseGesture.HoldUp),
        // Key 2 — translate / search button
        [0x35] = (MouseKey.Secondary, MouseGesture.Click), [0xB8] = (MouseKey.Secondary, MouseGesture.Click),
        [0x41] = (MouseKey.Secondary, MouseGesture.DoubleClick),
        [0x31] = (MouseKey.Secondary, MouseGesture.HoldDown), [0xBA] = (MouseKey.Secondary, MouseGesture.HoldDown),
        [0x32] = (MouseKey.Secondary, MouseGesture.HoldUp), [0xBB] = (MouseKey.Secondary, MouseGesture.HoldUp),
        // Key 3 — AI button
        [0x42] = (MouseKey.Ai, MouseGesture.Click), [0xB4] = (MouseKey.Ai, MouseGesture.Click), [0x8E] = (MouseKey.Ai, MouseGesture.Click), [0x90] = (MouseKey.Ai, MouseGesture.Click),
        [0x9F] = (MouseKey.Ai, MouseGesture.Click), [0xAA] = (MouseKey.Ai, MouseGesture.Click), [0xAC] = (MouseKey.Ai, MouseGesture.Click), [0xC0] = (MouseKey.Ai, MouseGesture.Click),
        [0x43] = (MouseKey.Ai, MouseGesture.DoubleClick), [0x8F] = (MouseKey.Ai, MouseGesture.DoubleClick), [0xAB] = (MouseKey.Ai, MouseGesture.DoubleClick), [0xAF] = (MouseKey.Ai, MouseGesture.DoubleClick), [0xC3] = (MouseKey.Ai, MouseGesture.DoubleClick),
        [0x44] = (MouseKey.Ai, MouseGesture.HoldDown), [0xB6] = (MouseKey.Ai, MouseGesture.HoldDown),
        [0x45] = (MouseKey.Ai, MouseGesture.HoldUp), [0xB7] = (MouseKey.Ai, MouseGesture.HoldUp),
        // Side buttons
        [0x46] = (MouseKey.Side1, MouseGesture.Click), [0x47] = (MouseKey.Side1, MouseGesture.DoubleClick), [0x48] = (MouseKey.Side1, MouseGesture.HoldDown), [0x49] = (MouseKey.Side1, MouseGesture.HoldUp),
        [0x50] = (MouseKey.Side2, MouseGesture.Click), [0xA2] = (MouseKey.Side2, MouseGesture.Click), [0x51] = (MouseKey.Side2, MouseGesture.DoubleClick), [0x52] = (MouseKey.Side2, MouseGesture.HoldDown), [0x53] = (MouseKey.Side2, MouseGesture.HoldUp), [0xA3] = (MouseKey.Side2, MouseGesture.HoldUp),
        // Cancel
        [0x9B] = (MouseKey.Cancel, MouseGesture.Click),
    }.ToFrozenDictionary();

    public static string KeyName(MouseKey key) => key switch
    {
        MouseKey.Primary => T("Голосовая кнопка"),
        MouseKey.Secondary => T("Кнопка «Поиск»"),
        MouseKey.Ai => T("Кнопка «AI»"),
        MouseKey.Side1 => T("Боковая кнопка 1"),
        MouseKey.Side2 => T("Боковая кнопка 2"),
        MouseKey.Keyboard => T("Клавиатура"),
        MouseKey.Cancel => T("Кнопка отмены"),
        _ => T("Неизвестная кнопка"),
    };

    public static string GestureName(MouseGesture g) => g switch
    {
        MouseGesture.Click => T("щелчок"),
        MouseGesture.DoubleClick => T("двойной щелчок"),
        MouseGesture.HoldDown => T("удержание (нажата)"),
        MouseGesture.HoldUp => T("удержание (отпущена)"),
        _ => g.ToString(),
    };

    public static bool IsAudio(ReadOnlySpan<byte> report) => report.Length > 7 && report[0] == ReportAudio;

    public enum FrameKind { Audio, Status, Ack, Button, IgnoredControl, Noise }

    /// <summary>What an input report is. Only audio reaches the capture; only buttons reach the router.</summary>
    public static FrameKind ClassifyFrame(ReadOnlySpan<byte> report)
    {
        if (IsAudio(report))
            return FrameKind.Audio;
        if (TryGetStatus(report, out _, out _, out _))
            return FrameKind.Status;
        if (!TryGetControlCode(report, out var code))
            return FrameKind.Noise;
        if (code is >= CmdOpenMic and <= CmdLedOff)
            return FrameKind.Ack;
        if (IgnoredCodes.Contains(code))
            return FrameKind.IgnoredControl;
        return TryClassify(code, DateTimeOffset.Now, out _) ? FrameKind.Button : FrameKind.Noise;
    }

    /// <summary>Control code for an 0xA6 report (byte 3) or a dongle frame 4D len cmd .. 4C (byte 2 of the frame).</summary>
    public static bool TryGetControlCode(ReadOnlySpan<byte> report, out byte code)
    {
        code = 0;
        if (report.Length >= 4 && report[0] == ReportControl)
        {
            code = report[3];
            return true;
        }
        if (report.Length >= 4 && report[0] != ReportAudio && report[0] != 0x03 && report[0] != 0x01)
        {
            var start = report.IndexOf((byte)0x4D);
            if (start >= 0 && report.Length > start + 3)
            {
                var end = report[(start + 3)..].IndexOf((byte)0x4C);
                if (end >= 0)
                {
                    code = report[start + 2];
                    return true;
                }
            }
        }
        return false;
    }

    public static bool TryClassify(byte code, DateTimeOffset time, out ButtonEvent ev)
    {
        if (Codes.TryGetValue(code, out var kg))
        {
            ev = new ButtonEvent(kg.Item1, kg.Item2, code, time);
            return true;
        }
        ev = default;
        return false;
    }

    /// <summary>Periodic frame A6 08 4D 69 00 &lt;byte5&gt; .. 4C. Byte 5 is constant here (0x57) and may be battery.</summary>
    public static bool TryGetStatus(ReadOnlySpan<byte> report, out byte b5, out byte b6, out byte b8)
    {
        b5 = b6 = b8 = 0;
        if (report.Length >= 10 && report[0] == ReportControl && report[1] == 0x08 && report[3] == 0x69)
        {
            b5 = report[5];
            b6 = report[6];
            b8 = report[8];
            return true;
        }
        return false;
    }

    public static byte[] BuildCommand(byte op, int reportLength)
    {
        var report = new byte[Math.Max(reportLength, 5)];
        report[0] = ReportControl;
        report[1] = 0x03;
        report[2] = 0x4D;
        report[3] = op;
        report[4] = 0x4C;
        return report;
    }

    public static MouseTransport TransportFor(ushort productId) => productId switch
    {
        DongleProductId => MouseTransport.Dongle,
        BluetoothProductId => MouseTransport.Bluetooth,
        _ => MouseTransport.None,
    };
}

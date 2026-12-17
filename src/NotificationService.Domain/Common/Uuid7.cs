using System.Security.Cryptography;

namespace NotificationService.Domain.Common;

/// <summary>
/// RFC 9562 UUID version 7: 48-bit Unix-millisecond timestamp, 12-bit counter, 62 random bits.
/// Time-ordered, so new rows append to the end of B-tree indexes instead of fragmenting them, and monotonic within
/// the process (RFC 9562 §6.2 method 1): ids created in the same millisecond still sort in creation order.
/// </summary>
public static class Uuid7
{
    private const int MaxCounter = 0xFFF;
    private static readonly object Gate = new();
    private static long _lastMs = -1;
    private static int _counter;

    public static Guid NewGuid() => NewGuid(DateTimeOffset.UtcNow);

    public static Guid NewGuid(DateTimeOffset timestamp)
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        long ms;
        int counter;
        lock (Gate)
        {
            ms = Math.Max(timestamp.ToUnixTimeMilliseconds(), _lastMs);
            if (ms == _lastMs)
            {
                if (_counter == MaxCounter)
                {
                    // Counter exhausted in this millisecond: borrow the next one.
                    ms++;
                    _counter = bytes[7] & 0x7F; // seed in the lower half, leaving room to count up
                }
                else
                {
                    _counter++;
                }
            }
            else
            {
                _counter = ((bytes[6] & 0x07) << 8) | bytes[7]; // random start below 0x800
            }

            _lastMs = ms;
            counter = _counter;
        }

        bytes[0] = (byte)(ms >> 40);
        bytes[1] = (byte)(ms >> 32);
        bytes[2] = (byte)(ms >> 24);
        bytes[3] = (byte)(ms >> 16);
        bytes[4] = (byte)(ms >> 8);
        bytes[5] = (byte)ms;

        bytes[6] = (byte)(0x70 | (counter >> 8)); // version 7 + counter high nibble
        bytes[7] = (byte)counter;
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant

        return new Guid(bytes, bigEndian: true);
    }
}

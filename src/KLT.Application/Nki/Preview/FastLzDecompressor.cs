namespace KLT.Application.Nki.Preview;

/// <summary>
/// Bounded and verified FastLZ decompressor (levels 1 and 2).
/// Ported from KLiV.Core.NkiPreview.
/// </summary>
public static class FastLzDecompressor
{
    public static byte[] Expand(ReadOnlySpan<byte> input, int expectedLength)
    {
        if (expectedLength < 0)
            throw new ArgumentOutOfRangeException(nameof(expectedLength));
        if (expectedLength == 0)
            return input.IsEmpty ? [] : throw new InvalidDataException("Unexpected FastLZ payload for empty output.");
        if (input.IsEmpty)
            throw new InvalidDataException("Truncated FastLZ stream.");

        var output = new byte[expectedLength];
        int inPos = 0;
        int outPos = 0;

        byte first = input[inPos++];
        int level = first >> 5;
        if (level > 1)
            throw new InvalidDataException($"Unknown FastLZ level: {level}.");

        int control = first & 31;
        while (true)
        {
            if (control < 32)
            {
                int copyLen = control + 1;
                if (inPos + copyLen > input.Length)
                    throw new InvalidDataException("Truncated FastLZ literal run.");
                if (outPos + copyLen > expectedLength)
                    throw new InvalidDataException("FastLZ output longer than declared.");

                input.Slice(inPos, copyLen).CopyTo(output.AsSpan(outPos, copyLen));
                inPos += copyLen;
                outPos += copyLen;
            }
            else
            {
                int count = (control >> 5) + 2;
                if ((control >> 5) == 7)
                {
                    while (true)
                    {
                        if (inPos >= input.Length)
                            throw new InvalidDataException("Truncated FastLZ match length.");
                        byte extra = input[inPos++];
                        count += extra;
                        if (level == 0 || extra != 255)
                            break;
                    }
                }

                if (inPos >= input.Length)
                    throw new InvalidDataException("Truncated FastLZ distance.");
                int low = input[inPos++];
                int distance = ((control & 31) << 8) + low + 1;

                if (level == 1 && (control & 31) == 31 && low == 255)
                {
                    if (inPos + 2 > input.Length)
                        throw new InvalidDataException("Truncated FastLZ extended distance.");
                    distance = 8192 + (input[inPos] << 8) + input[inPos + 1];
                    inPos += 2;
                }

                int from = outPos - distance;
                if (from < 0)
                    throw new InvalidDataException("FastLZ reference before start of output.");
                if (count > expectedLength - outPos)
                    throw new InvalidDataException("FastLZ output longer than declared.");

                // Forward byte-by-byte copy handles overlapping matches.
                for (int i = 0; i < count; i++)
                    output[outPos++] = output[from++];
            }

            if (inPos >= input.Length)
                break;

            control = input[inPos++];
        }

        if (outPos != expectedLength)
            throw new InvalidDataException($"FastLZ output length mismatch: got {outPos}, expected {expectedLength}.");

        return output;
    }
}

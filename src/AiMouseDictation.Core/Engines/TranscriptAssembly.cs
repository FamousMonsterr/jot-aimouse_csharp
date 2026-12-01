using System.Text;

namespace AiMouseDictation.Core.Engines;

/// <summary>Glues the pieces of text a recognizer sends for one utterance into one string.
/// The MicLink cloud splits a long phrase with pauses into parts: the finished part arrives
/// as FIN, and LAST then holds only the text after the last pause. A FIN may also be a draft
/// of the same piece that LAST later refines, so drafts must not be doubled.</summary>
public static class TranscriptAssembly
{
    public static string Norm(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>True when a and b are text of the same piece of speech (one is a draft of the other).</summary>
    public static bool SamePart(string a, string b)
    {
        var na = Norm(a);
        var nb = Norm(b);
        if (na.Length == 0 || nb.Length == 0)
            return true;
        var pa = " " + na + " ";
        var pb = " " + nb + " ";
        if (pb.Contains(pa) || pa.Contains(pb))
            return true;
        var shorter = na.Length <= nb.Length ? na : nb;
        var longer = ReferenceEquals(shorter, na) ? nb : na;
        var common = 0;
        while (common < shorter.Length && common < longer.Length && shorter[common] == longer[common])
            common++;
        if (common < 0.6 * shorter.Length)
            return false;
        // A lone short word («да», «нет») that runs into another word is a separate remark.
        return !(common == shorter.Length && shorter.Length <= 3 && common < longer.Length && char.IsLetter(longer[common]));
    }

    /// <summary>Joins the parts without doubling drafts of the same piece.</summary>
    public static string Assemble(IEnumerable<string> parts)
    {
        var output = new List<string>();
        foreach (var txt in parts)
        {
            var n = Norm(txt);
            if (n.Length == 0)
                continue;
            // A new text may be the full version of several previous parts at once.
            var k = 0;
            while (k < output.Count && (" " + Norm(output[output.Count - 1 - k]) + " ").Contains(" " + n + " "))
                k++;
            if (k > 0)
            {
                if (n.Length >= Norm(output[output.Count - k]).Length)
                {
                    output.RemoveRange(output.Count - k, k);
                    output.Add(txt);
                }
                continue;
            }
            if (output.Count > 0 && SamePart(output[^1], txt))
            {
                if (n.Length > Norm(output[^1]).Length)
                    output[^1] = txt;
                continue;
            }
            output.Add(txt);
        }
        return string.Join(' ', output);
    }
}

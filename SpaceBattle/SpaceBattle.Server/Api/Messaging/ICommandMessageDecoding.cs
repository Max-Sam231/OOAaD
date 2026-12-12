using System.Diagnostics.CodeAnalysis;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public interface ICommandMessageDecoding
    {
        bool TryDecode(ReadOnlySpan<byte> utf8Json, [MaybeNullWhen(false)] out CommandDescription message, out string errorCode);
        ReadOnlyMemory<byte> EncodeError(string code, string gameId, string message);
    }
}

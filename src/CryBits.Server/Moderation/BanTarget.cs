using CryBits.Persistence.Models;

namespace CryBits.Server.Moderation;

internal readonly record struct BanTarget(BanKind Kind, string Key);

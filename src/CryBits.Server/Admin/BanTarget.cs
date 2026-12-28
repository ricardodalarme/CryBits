using CryBits.Persistence.Models;

namespace CryBits.Server.Admin;

internal readonly record struct BanTarget(BanKind Kind, string Key);

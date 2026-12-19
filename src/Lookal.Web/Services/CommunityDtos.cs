namespace Lookal.Web.Services;

// input dto pag gagawa ng bagong community (admin use)
public sealed record CreateCommunityDto(
    string Name,
    double CenterLat,
    double CenterLng,
    double RadiusKm,
    string InviteCode);

// input dto pag mag-uupdate ng community details (admin use)
public sealed record UpdateCommunityDto(
    string Name,
    double CenterLat,
    double CenterLng,
    double RadiusKm,
    string InviteCode);

// read-only summary dto ng community pra sa listing at invite code lookup
public sealed record CommunitySummaryDto(
    Guid Id,
    string Name,
    double CenterLat,
    double CenterLng,
    double RadiusKm,
    string InviteCode,
    bool IsActive,
    DateTime CreatedAtUtc);

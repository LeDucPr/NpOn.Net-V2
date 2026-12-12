using System.ComponentModel.DataAnnotations;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums.MarkerAttributes;

namespace Common.Extensions.NpOn.CommonEnums.AppConfigEnums;

/// <summary>
/// Downstream microservice endpoint URLs resolved from the <c>ServiceUrls</c> configuration section
/// (for example <c>ServiceUrls:Account</c>), with automatic fallback to legacy flat keys (<c>AccountServiceUrl</c>).
/// </summary>
[AppConfig]
public enum EUrlConfiguration
{
    [Display(Name = "ServiceUrls:Account")] AccountServiceUrl, // - string
    [Display(Name = "ServiceUrls:Query")] QueryServiceUrl, // - string
    [Display(Name = "ServiceUrls:Tracker")] TrackerServiceUrl, // - string
}

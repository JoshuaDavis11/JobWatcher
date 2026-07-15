using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace JobWatcher
{
    public record OrganizationDto(string? name, string? slug);
    public record CampaignDto(IntervalDto? interval, string? id, string? title, string? slug, List<string>? locations);
    public record IntervalDto(DateTimeOffset? start, DateTimeOffset? end);
    public record SearchResultItem(List<CampaignDto>? campaigns, [property: JsonPropertyName("customer_organization")] OrganizationDto? organization);
}

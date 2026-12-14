namespace Artskart3.Core.Application.DTOs;

public readonly record struct ObservationImageCountsDto(
    int ObservationCount,
    int ObservationsWithImagesCount,
    int ImageCount);

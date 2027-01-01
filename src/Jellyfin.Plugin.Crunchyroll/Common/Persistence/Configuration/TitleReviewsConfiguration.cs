using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Plugin.Crunchyroll.Common.Persistence.Configuration;

public class TitleReviewsConfiguration : IEntityTypeConfiguration<TitleReviews>
{
    public void Configure(EntityTypeBuilder<TitleReviews> builder)
    {
        builder.ToTable("Reviews");

        builder.Property(x => x.Id)
            .IsRequired();

        builder.HasIndex(x => new { x.CrunchyrollSeriesId, x.Language })
            .IsUnique();
    }
}
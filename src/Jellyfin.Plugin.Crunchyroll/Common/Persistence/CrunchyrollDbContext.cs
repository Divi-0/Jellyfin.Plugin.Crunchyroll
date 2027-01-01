using Jellyfin.Plugin.Crunchyroll.Common.Persistence.Configuration;
using Jellyfin.Plugin.Crunchyroll.Domain.Entities;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.Entites;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jellyfin.Plugin.Crunchyroll.Common.Persistence;

public class CrunchyrollDbContext : DbContext
{
    public DbSet<TitleMetadata> TitleMetadata { get; set; }
    public DbSet<Season> Seasons { get; set; }
    public DbSet<Episode> Episodes { get; set; }
    public DbSet<EpisodeComments> Comments { get; set; }
    public DbSet<TitleReviews> Reviews { get; set; }

    public string DbPath { get; }

    public CrunchyrollDbContext()
    {
        DbPath = PluginDataPath.DatabaseFile;
    }
    
    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseSqlite($"Data Source={DbPath}");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        //the other configurations were never applied and do not match the existing tables
        modelBuilder.ApplyConfiguration(new EpisodeCommentsConfiguration());
        modelBuilder.ApplyConfiguration(new TitleReviewsConfiguration());
    }
}
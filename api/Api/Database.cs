using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

public class Analysis
{
    public int Id { 
        get; 
        set; 
        }
    [MaxLength(200)] public string Url { 
        get; 
        set; 
        } = "";
    public DateTime AnalyzedAt { 
        get; 
        set; }
    public List<FileResult> Files { 
        get; 
        set; } = new();
}

public class FileResult
{
    public int Id { 
        get; 
        set; }
    public string Path { 
        get; 
        set; } = "";
    public int Changes { 
        get; 
        set; }
    public int Fixes { 
        get; 
        set; }
    public double Score { 
        get; 
        set; }
}

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Analysis> Analyses => Set<Analysis>();
}
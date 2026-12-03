using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using TestProject.Middleware;
using TestProject.Options;
using TestProject.Services;

namespace TestProject;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var fileBrowserSection = builder.Configuration.GetSection(FileBrowserOptions.SectionName);
        builder.Services.Configure<FileBrowserOptions>(fileBrowserSection);

        var maxUploadBytes = fileBrowserSection.GetValue<long?>("MaxUploadSizeBytes") ?? 100L * 1024 * 1024;
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = maxUploadBytes;
        });
        builder.Services.Configure<FormOptions>(form =>
        {
            form.MultipartBodyLengthLimit = maxUploadBytes;
        });

        builder.Services.AddSingleton<ISafePathResolver, SafePathResolver>();
        builder.Services.AddScoped<IFileSystemService, FileSystemService>();

        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();

        builder.Services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        var app = builder.Build();

        app.UseExceptionHandler();
        app.UseHttpsRedirection();

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapControllers();

        app.Run();
    }
}
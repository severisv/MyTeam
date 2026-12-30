module MyTeam.Program

open System
open System.IO
open Microsoft.AspNetCore.Hosting
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open SlackLogger
open Microsoft.AspNetCore.Builder
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.DependencyInjection
open MyTeam.Models
open Microsoft.AspNetCore.Identity
open Microsoft.AspNetCore.Authentication.Cookies
open Services.Utils
open Giraffe
open Newtonsoft.Json
open Newtonsoft.Json.Converters
open Microsoft.AspNetCore.DataProtection
open System.Globalization

let configureServices (ctx: HostBuilderContext) (services: IServiceCollection) =
    let env = ctx.HostingEnvironment
    let configuration = ctx.Configuration

    let readOnly = ReadOnlyDatabase.isEnabled configuration

    services.AddDbContext<ApplicationDbContext> (fun (provider: IServiceProvider) (options: DbContextOptionsBuilder) ->
        options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"))
        |> ignore

        if readOnly then
            let logger =
                provider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("MyTeam.ReadOnlyDatabase")

            options.AddInterceptors(ReadOnlyDatabase.interceptors logger)
            |> ignore)
    |> ignore


    services
        .ConfigureApplicationCookie(fun o ->
            o.ExpireTimeSpan <- TimeSpan.FromDays(16.0)
            o.Cookie.Name <- "_myt"
            o.SlidingExpiration <- true

            )
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddFacebook(fun o ->
            o.AppId <- configuration.["Authentication:Facebook:AppId"]
            o.AppSecret <- configuration.["Authentication:Facebook:AppSecret"])
    |> ignore

    services
        .AddMemoryCache()
        .AddAntiforgery()
        .AddGiraffe()
        .AddHttpClient()
        .AddAuthorization()
        .AddIdentity<ApplicationUser, IdentityRole>(fun o ->
            o.Password.RequireDigit <- false
            o.Password.RequireUppercase <- false
            o.Password.RequireNonAlphanumeric <- false
            o.Password.RequiredLength <- 7)
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders()
    |> ignore


    if not <| env.IsDevelopment() then
        services
            .AddDataProtection()
            // Store keys in Cloud Storage so that multiple instances
            // of the web application see the same keys.
            .PersistKeysToGoogleCloudStorage(
                "breddefotball_dataprotection",
                configuration.["DataProtection:Object"]
            )
            // Protect the keys with Google KMS for encryption and fine-
            // grained access control.
            .ProtectKeysWithGoogleKms(
                configuration.["DataProtection:KmsKeyName"]
            )
        |> ignore

    services
        .Configure<CloudinarySettings>(configuration.GetSection("Integration:Cloudinary"))
        .Configure<FacebookOptions>(configuration.GetSection("Authentication:Facebook"))
        .Configure<AssetHashes>(configuration.GetSection("AssetHashes"))
    |> ignore


    services.AddTransient<EmailSender>() |> ignore

    let settings = JsonSerializerSettings()
    settings.ContractResolver <- Serialization.CamelCasePropertyNamesContractResolver()
    settings.Converters.Add(OptionConverter())
    settings.Converters.Add(IdiomaticDuConverter())
    settings.Converters.Add(StringEnumConverter())

    services.AddSingleton<Json.ISerializer>(Giraffe.NewtonsoftJson.Serializer(settings))
    |> ignore





let configureApp (app: IApplicationBuilder) =
    let env = app.ApplicationServices.GetService<IWebHostEnvironment>()

    let logger =
        app
            .ApplicationServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("MyTeam.Startup")

    if ReadOnlyDatabase.isEnabled (app.ApplicationServices.GetRequiredService<IConfiguration>()) then
        logger.LogWarning("Database mode: READ-ONLY. Migrations are skipped and writes are blocked.")
    else
        // Create a scope to resolve scoped services
        use scope = app.ApplicationServices.CreateScope()
        let dbContext = scope.ServiceProvider.GetService<ApplicationDbContext>()
        dbContext.Database.Migrate()

    let staticFiles = StaticFileOptions()

    // The asset URLs have no version hash in development, so make the browser check for a newer file on every load
    if env.IsDevelopment() then
        staticFiles.OnPrepareResponse <- fun file -> file.Context.Response.Headers.["Cache-Control"] <- "no-cache"

    app
        .UseStaticFiles(staticFiles)
        .UseAuthentication()
        .UseAuthorization()
    |> ignore


    let cultureInfo = new CultureInfo("nb-NO")
    CultureInfo.DefaultThreadCurrentCulture <- cultureInfo
    CultureInfo.DefaultThreadCurrentUICulture <- cultureInfo

    if env.EnvironmentName = "Development" then
        app.UseDeveloperExceptionPage() |> ignore
        app.UseGiraffe Server.App.webApp
    else
        app
            .UseGiraffeErrorHandler(Server.ErrorHandling.errorHandler)
            .UseGiraffe Server.App.webApp




let configureAppsettings (ctx: HostBuilderContext) (config: IConfigurationBuilder) =
    config
        .SetBasePath(ctx.HostingEnvironment.ContentRootPath)
        .AddJsonFile("appsettings.json")
        .AddJsonFile(sprintf "appsettings.%s.json" ctx.HostingEnvironment.EnvironmentName, true, true)
        .AddEnvironmentVariables()
    |> ignore

    // Local development: `dotnet user-secrets set ...` in src/server
    if ctx.HostingEnvironment.IsDevelopment() then
        config.AddUserSecrets(Reflection.Assembly.GetExecutingAssembly(), true)
        |> ignore

let configureLogging (ctx: HostBuilderContext) (logging: ILoggingBuilder) =
    logging
        .AddConfiguration(ctx.Configuration.GetSection("Logging"))
        .AddConsole()
        .AddDebug()
    |> ignore

    // SlackLogger throws on startup without a webhook, so skip it when none is configured (local dev)
    if not (String.IsNullOrWhiteSpace ctx.Configuration.["Logging:Slack:WebhookUrl"]) then
        logging.AddSlack() |> ignore



[<EntryPoint>]
let main argv =
    ReadOnlyDatabase.ensureNoArguments argv

    HostBuilder()
        .UseContentRoot(Directory.GetCurrentDirectory())
        .ConfigureAppConfiguration(Action<HostBuilderContext, IConfigurationBuilder> configureAppsettings)
        .ConfigureServices(Action<HostBuilderContext, IServiceCollection> configureServices)
        .ConfigureLogging(configureLogging)
        .ConfigureWebHostDefaults(fun webBuilder ->
            webBuilder
                .UseIISIntegration()
                .Configure(configureApp)
            |> ignore)
        .Build()
        .Run()

    0

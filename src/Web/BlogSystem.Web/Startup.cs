namespace BlogSystem.Web
{
    using System;
    using System.Reflection;

    using BlogSystem.Common;
    using BlogSystem.Data;
    using BlogSystem.Data.Common;
    using BlogSystem.Data.Common.Repositories;
    using BlogSystem.Data.Models;
    using BlogSystem.Data.Repositories;
    using BlogSystem.Data.Seeding;
    using BlogSystem.Services;
    using BlogSystem.Services.Data;
    using BlogSystem.Services.Mapping;
    using BlogSystem.Services.YouTube;
    using BlogSystem.Web.ViewModels;
    using Hangfire;
    using Hangfire.Console;
    using Hangfire.Dashboard;
    using Hangfire.SqlServer;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Hosting;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Diagnostics;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Hosting;

    public class Startup
    {
        private readonly IConfiguration configuration;
        private readonly IWebHostEnvironment env;

        public Startup(IConfiguration configuration, IWebHostEnvironment env)
        {
            this.configuration = configuration;
            this.env = env;
        }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            //// services.AddHangfire(
            ////     config => config.SetDataCompatibilityLevel(CompatibilityLevel.Version_170)
            ////         .UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UseSqlServerStorage(
            ////             this.configuration.GetConnectionString("DefaultConnection"),
            ////             new SqlServerStorageOptions
            ////             {
            ////                 CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
            ////                 SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
            ////                 QueuePollInterval = TimeSpan.Zero,
            ////                 UseRecommendedIsolationLevel = true,
            ////                 UsePageLocksOnDequeue = true,
            ////                 DisableGlobalLocks = true,
            ////             }).UseConsole());
            //// if (this.env.IsProduction())
            //// {
            ////     services.AddHangfireServer(options => options.WorkerCount = 2);
            //// }

            // EF Core 11 targets SQL Server 2022 (compatibility level 160) by default, which SQL Server 2019
            // does not fully support. Stay on level 150 (SQL Server 2019), the EF Core 10 default.
            services.AddDbContext<ApplicationDbContext>(
                options => options.UseSqlServer(
                        this.configuration.GetConnectionString("DefaultConnection"),
                        sqlServerOptions => sqlServerOptions.UseCompatibilityLevel(150))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));

            services.AddDefaultIdentity<ApplicationUser>(IdentityOptionsProvider.GetIdentityOptions)
                .AddRoles<ApplicationRole>().AddEntityFrameworkStores<ApplicationDbContext>();

            services.Configure<CookiePolicyOptions>(
                options =>
                    {
                        options.CheckConsentNeeded = context => true;
                        options.MinimumSameSitePolicy = SameSiteMode.None;
                    });

            services.AddDatabaseDeveloperPageExceptionFilter();

            // TempData carries the administration status messages across redirects,
            // so its cookie has to work even before the user accepts the cookie policy.
            services.Configure<CookieTempDataProviderOptions>(options => options.Cookie.IsEssential = true);

            services.AddControllersWithViews();
            services.AddRazorPages();

            services.AddSingleton(this.configuration);

            // WebOptimizer (bundling and minification).
            // Cache busting is handled by WebOptimizer's tag helpers, which require
            // @addTagHelper *, WebOptimizer.Core in _ViewImports.cshtml to activate.
            services.AddWebOptimizer(
                pipeline =>
                    {
                        pipeline.AddCssBundle("/css/site.min.css", "css/site.css");
                        pipeline.AddCssBundle("/css/admin.min.css", "css/admin.css");
                        pipeline.AddJavaScriptBundle("/js/site.min.js", "js/site.js");
                    },
                options => options.EnableTagHelperBundling = true);

            // Data repositories
            services.AddScoped(typeof(IDeletableEntityRepository<>), typeof(EfDeletableEntityRepository<>));
            services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
            services.AddScoped<IDbQueryRunner, DbQueryRunner>();

            // Application services
            services.AddTransient<IBlogUrlGenerator, BlogUrlGenerator>();
            services.AddTransient<IYouTubeUrlParser, YouTubeUrlParser>();
            services.AddTransient<ILatestVideosProvider, LatestVideosProvider>();
            services.AddTransient<IYouTubeChannelVideosFetcher>(
                s => new YouTubeChannelVideosFetcher(this.configuration["YouTube:ApiKey"]));
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            MappingConfig.RegisterMappings(typeof(ErrorViewModel).GetTypeInfo().Assembly);

            // Seed data on application startup
            using (var serviceScope = app.ApplicationServices.CreateScope())
            {
                var dbContext = serviceScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                dbContext.Database.Migrate();
                new ApplicationDbContextSeeder().SeedAsync(dbContext, serviceScope.ServiceProvider).GetAwaiter().GetResult();
            }

            //// this.SeedHangfireJobs(recurringJobManager);

            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
                app.UseMigrationsEndPoint();
            }
            else
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseWebOptimizer();
            app.UseStaticFiles();
            app.UseCookiePolicy();

            app.UseRouting();

            app.UseAuthentication();
            app.UseAuthorization();

            if (env.IsProduction())
            {
                //// app.UseHangfireDashboard(
                ////     "/hangfire",
                ////     new DashboardOptions { Authorization = new[] { new HangfireAuthorizationFilter() } });
            }

            app.UseEndpoints(
                endpoints =>
                    {
                        endpoints.MapControllerRoute(
                            "index.html",
                            "index.html",
                            new { controller = "Home", action = "Index" });
                        endpoints.MapControllerRoute(
                            "Blog post",
                            "Blog/{year}/{month}/{title}/{id}",
                            new { controller = "Blog", action = "Post" });
                        endpoints.MapControllerRoute(
                            "Page",
                            "Pages/{permalink}",
                            new { controller = "Pages", action = "Page" });
                        endpoints.MapControllerRoute(
                            "areaRoute",
                            "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");
                        endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
                        endpoints.MapRazorPages();
                    });
        }

        private void SeedHangfireJobs(IRecurringJobManager recurringJobManager)
        {
        }

        private class HangfireAuthorizationFilter : IDashboardAuthorizationFilter
        {
            public bool Authorize(DashboardContext context)
            {
                var httpContext = context.GetHttpContext();
                return httpContext.User.IsInRole(GlobalConstants.AdministratorRoleName);
            }
        }
    }
}

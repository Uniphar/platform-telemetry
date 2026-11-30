using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Uniphar.Platform.Telemetry.Tests;

[TestClass]
public class TelemetryProcessorTests
{
    [TestMethod]
    public void WithProcessor_ReturnsSameBuilder()
    {
        var builder = Host.CreateApplicationBuilder().RegisterOpenTelemetry("test-app");
        using var processor = new CallbackProcessor(_ => { });

        builder.WithProcessor(processor).Should().BeSameAs(builder);
    }

    [TestMethod]
    public void WithProcessor_RejectsNull()
    {
        var builder = Host.CreateApplicationBuilder().RegisterOpenTelemetry("test-app");

        var act = () => builder.WithProcessor(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [TestMethod]
    public void WithProcessor_AfterBuild_Throws()
    {
        var appBuilder = CreateAppBuilder();
        var builder = appBuilder.RegisterOpenTelemetry("test-app");
        builder.Build();
        using var processor = new CallbackProcessor(_ => { });

        var act = () => builder.WithProcessor(processor);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Build()*");
    }

    [TestMethod]
    [DoNotParallelize]
    public void Build_RunsProcessorsInRegistrationOrder_BeforeExport()
    {
        var sourceName = $"processor-tests-{Guid.NewGuid()}";
        var exported = new List<Dictionary<string, object?>>();
        var appBuilder = CreateAppBuilder();
        appBuilder.RegisterOpenTelemetry(sourceName)
            .WithProcessor(new CallbackProcessor(activity => activity.SetTag("test.remove", null)))
            .WithProcessor(new CallbackProcessor(activity =>
                activity.SetTag("test.removed", activity.GetTagItem("test.remove") is null)))
            .Build();
        appBuilder.Services.AddOpenTelemetry().WithTracing(tracing =>
            tracing.AddProcessor(new SimpleActivityExportProcessor(new TagExporter(exported))));
        using var host = appBuilder.Build();
        _ = host.Services.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource(sourceName);

        using (var activity = source.StartActivity("test-operation"))
        {
            activity.Should().NotBeNull();
            activity.SetTag("test.remove", "value-to-remove");
            activity.SetTag("test.keep", "value-to-keep");
        }

        var span = exported.Should().ContainSingle().Subject;
        span.Should().NotContainKey("test.remove");
        span["test.removed"].Should().Be(true);
        span["test.keep"].Should().Be("value-to-keep");
    }

    private static HostApplicationBuilder CreateAppBuilder()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "";
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:4317";
        return builder;
    }

    private sealed class CallbackProcessor(Action<Activity> onEnd) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity) => onEnd(activity);
    }

    private sealed class TagExporter(List<Dictionary<string, object?>> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
                exported.Add(activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value));

            return ExportResult.Success;
        }
    }
}

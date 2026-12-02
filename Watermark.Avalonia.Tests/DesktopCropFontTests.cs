using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopCropFontTests
{
    [Theory][InlineData(400)][InlineData(500)][InlineData(700)]
    public async Task CropBoldReadout_UsesTheRequestedStyleWithoutChangingGlobalFaces(int firstWeight)
    {
        var directory=Path.Combine(AppContext.BaseDirectory,"font-metrics-probe");var start=new ProcessStartInfo("dotnet"){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add(Path.Combine(directory,"Watermark.FontMetrics.Probe.dll"));start.ArgumentList.Add(firstWeight.ToString());start.ArgumentList.Add("crop");
        using var process=Process.Start(start)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try{await process.WaitForExitAsync(timeout.Token);}finally{if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}}
        var output=await stdout;var error=await stderr;Assert.True(process.ExitCode==0,output+error);
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../artifacts/test-results"));File.WriteAllText(Path.Combine(root,$"crop-bold-first-{firstWeight}.json"),output);
        using var json=JsonDocument.Parse(output);var sample=json.RootElement;Assert.Equal(700,sample.GetProperty("declaredWeight").GetInt32());
        Assert.All(sample.GetProperty("runs").EnumerateArray(),run=>Assert.Equal(700,run.GetProperty("weight").GetInt32()));
        Assert.InRange(Math.Abs(sample.GetProperty("width").GetDouble()-23.2578125),0,.01);Assert.True(sample.GetProperty("globalFaceUnchanged").GetBoolean());Assert.True(sample.GetProperty("globalFaceUsableAfterRemoval").GetBoolean());
    }
}

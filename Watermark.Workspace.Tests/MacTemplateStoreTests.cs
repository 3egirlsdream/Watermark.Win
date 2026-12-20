using System.Text.Json.Nodes;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task NewLocalTemplateUsesV2AndSavesNestedLayersThroughTheEditor()
    {
        await using var library = new WMNativeTemplateLibraryHost(root);
        var created = await library.Local.CreateLocalAsync(new WMNewPosterTemplateOptions(
            "Nested", new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed }, false, null));
        Assert.True(created.IsSuccess, created.Message);
        var path = library.ConfigPath(created.TemplateId!);
        var document = await Watermark.Editor.WMTemplateDocument.LoadAsync(path);
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, document.LayoutSchemaVersion);
        var editor = WMTemplateEditorState.Create(document);
        var card = WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
        var nested = WMControlTree.Add(editor.Draft, typeof(WMContainer), card.ID);
        var text = WMControlTree.Add(editor.Draft, typeof(WMText), nested.ID);
        Assert.Equal(WMPosition.Static, text.Style.Position);

        await library.Store.SaveForEditorAsync(editor.Draft, library.TemplatesRoot);

        var config = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, (int?)config["LayoutSchemaVersion"]);
        Assert.False(config.AsObject().ContainsKey("LayoutChains"));
        Assert.Equal(nested.ID, (string?)config["Texts"]?[0]?["PNode"]?["PID"]);
        var reopened = WMTemplateEditorState.Create(await Watermark.Editor.WMTemplateDocument.LoadAsync(path));
        Assert.Equal(nested.ID, WMControlTree.FindParent(reopened.Draft, text.ID)!.ID);
        Assert.Equal(card.ID, WMControlTree.FindParent(reopened.Draft, nested.ID)!.ID);
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    public async Task UnsupportedLayoutCannotOverwriteTheSavedTemplate()
    {
        var valid = new WMCanvas
        {
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed }
        };
        WMPosterAssetSlots.SetPrimaryEnabled(valid, false);
        var store = new WMTemplateStore();
        await store.SaveForEditorAsync(valid, root);
        var configPath = Path.Combine(root, valid.ID, "config.json");
        var saved = await File.ReadAllTextAsync(configPath);

        valid.LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion + 1;
        var error = await Assert.ThrowsAsync<WMTemplateValidationException>(() => store.SaveForEditorAsync(valid, root));

        Assert.Equal("LayoutSchemaVersion", Assert.Single(error.Errors).Field);
        Assert.Equal(saved, await File.ReadAllTextAsync(configPath));
    }

    [Fact]
    public async Task SaveForEditor_WritesCanonicalV2LayoutAndReopensWithIdenticalPixels()
    {
        Directory.CreateDirectory(root);
        var logoFile = Path.Combine(root, "logo.png");
        using (var bitmap = new SKBitmap(48, 30))
        {
            bitmap.Erase(SKColors.CornflowerBlue);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(logoFile, png.ToArray());
        }

        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = 2, BackgroundColor = "#f0e0d0", ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
        };
        var container = new WMContainer
        {
            PNode = new(0, "0"), BackgroundColor = "#345678", Angle = 59,
            Margin = new WMThickness(12), Transform = new WMTransform { Rotation = 59 }, Style = Absolute(8, 15, 60, 48)
        };
        container.Style.Transform.OffsetXPercent = 9;
        container.Style.Transform.Rotation = 7;
        var text = new WMText
        {
            PNode = new(0, container.ID), FontColor = "#ffffff", BorderColor = "#547F2670",
            Percent = 17, LetterSpacing = .4, Exifs = [new WMExifConfigInfo { Prefix = "Watermark", SeparatorAfter = "" }],
            Style = new WMStyle { Margin = new WMThickness(3) }
        };
        var logo = new WMLogo { PNode = new(2, "0"), Percent = 9, Path = logoFile, Style = Absolute(79, 22, 12, 16) };
        var line = new WMLine { PNode = new(1, "0"), Orientation = Orientation.Horizontal, Thickness = 3, Color = "#383838", Style = Absolute(12, 78, 52, 4) };
        line.LengthPercent = 52;
        container.Controls.Add(text);
        canvas.Children.AddRange([container, line, logo]);
        var renderer = new WatermarkHelper();
        var before = (await renderer.GenerationDesignPreviewAsync(canvas, null)).ImageBytes;
        Assert.NotEmpty(before);

        var store = new WMTemplateStore();
        await store.SaveForEditorAsync(canvas, root);
        var config = Path.Combine(root, canvas.ID, "config.json");
        var saved = await File.ReadAllTextAsync(config);
        var json = JsonNode.Parse(saved)!;
        Assert.Equal("#f0e0d0FF", (string?)json["BackgroundColor"]);
        foreach (var name in new[] { "Containers", "Texts", "Logos", "Lines" })
        {
            var node = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(json[name])));
            Assert.False(node.ContainsKey("Margin"));
            Assert.False(node.ContainsKey("Transform"));
            Assert.NotNull(node["Style"]?["Margin"]);
            Assert.NotNull(node["Style"]?["Transform"]);
        }
        var savedContainer = Assert.IsType<JsonObject>(json["Containers"]![0]);
        foreach (var field in new[] { "Angle", "ContainerAlignment", "HeightPercent", "HorizontalAlignment", "Orientation", "VerticalAlignment", "WidthPercent", "XOffset", "YOffset" })
            Assert.False(savedContainer.ContainsKey(field));
        Assert.Equal("#345678FF", (string?)savedContainer["BackgroundColor"]);
        Assert.Equal("#ffffffFF", (string?)json["Texts"]![0]!["FontColor"]);
        Assert.Equal("#547F2670", (string?)json["Texts"]![0]!["BorderColor"]);
        Assert.Null(json["Texts"]![0]!["Percent"]);
        Assert.Equal("#383838FF", (string?)json["Lines"]![0]!["Color"]);
        Assert.Equal(9, (double?)json["Logos"]![0]!["Percent"]);
        Assert.Equal("#345678", container.BackgroundColor);
        Assert.Equal(59, container.Angle);
        Assert.Equal(17, text.Percent);

        var reopened = await Watermark.Editor.WMTemplateDocument.LoadAsync(config);
        Assert.Equal(new[] { container.ID, line.ID, logo.ID }, reopened.Children.Select(control => control.ID));
        Assert.Equal(text.ID, Assert.Single(Assert.IsType<WMContainer>(reopened.Children[0]).Controls).ID);
        Assert.Equal(9, reopened.Children[0].Style.Transform.OffsetXPercent);
        Assert.Equal(7, reopened.Children[0].Style.Transform.Rotation);
        Assert.Equal(await File.ReadAllBytesAsync(logoFile), await File.ReadAllBytesAsync(Assert.IsType<WMLogo>(reopened.Children[2]).Path));
        Assert.Equal(before, (await renderer.GenerationDesignPreviewAsync(reopened, null)).ImageBytes);
        await store.SaveForEditorAsync(reopened, root);
        Assert.Equal(saved, await File.ReadAllTextAsync(config));
    }

    [Fact]
    public async Task Save_PackagesAllExifFragmentFontOverrides_WithoutChangingTheDraftPaths()
    {
        var external = Path.Combine(root, "external");
        Directory.CreateDirectory(external);
        var paths = Enumerable.Range(0, 4).Select(index => Path.Combine(external, $"font-{index}.ttf")).ToArray();
        for (var index = 0; index < paths.Length; index++)
            await File.WriteAllBytesAsync(paths[index], [(byte)index, 1, 2, 3]);
        var canvas = FixedWatermarkCanvas();
        var text = new WMText
        {
            PNode = new(0, "0"),
            Style = Absolute(10, 10, 80, 20),
            FontFamily = paths[0],
            Exifs = [new WMExifConfigInfo
            {
                Prefix = "Camera", Key = "Model", Suffix = "!",
                PrefixStyle = new WMFontStyle { Enabled = true, FontFamily = paths[1] },
                ValueStyle = new WMFontStyle { Enabled = true, FontFamily = paths[2] },
                SuffixStyle = new WMFontStyle { Enabled = true, FontFamily = paths[3] }
            }]
        };
        canvas.Children.Add(text);
        var library = Path.Combine(root, "library");
        await new WMTemplateStore().SaveAsync(canvas, library);
        var directory = Path.Combine(library, canvas.ID);
        var loaded = Global.ReadConfig(await File.ReadAllTextAsync(Path.Combine(directory, "config.json")));
        var references = Watermark.Editor.WMTemplateFontReferences.Enumerate(loaded).ToArray();
        Assert.Equal(4, references.Length);
        for (var index = 0; index < references.Length; index++)
        {
            var relative = references[index].Read();
            Assert.False(Path.IsPathRooted(relative));
            Assert.Equal(await File.ReadAllBytesAsync(paths[index]),
                await File.ReadAllBytesAsync(Path.Combine(directory, relative!)));
        }
        Assert.Equal(paths[0], text.FontFamily);
        Assert.Equal(paths[1], text.Exifs[0].PrefixStyle.FontFamily);
    }

    [Fact]
    public async Task InvalidCanvas_DoesNotReplaceExistingConfig()
    {
        var canvas = SplitCanvas();
        canvas.Children.Add(new WMContainer { ID = "DUPLICATE", Name = "one" });
        canvas.Children.Add(new WMContainer { ID = "DUPLICATE", Name = "two" });
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(directory);
        var config = Path.Combine(directory, "config.json");
        await File.WriteAllTextAsync(config, "original");

        await Assert.ThrowsAsync<WMTemplateValidationException>(
            () => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.Equal("original", await File.ReadAllTextAsync(config));
    }

    [Fact]
    public async Task ValidCanvas_ReplacesConfigAndRemovesTemporaryFile()
    {
        var canvas = SplitCanvas();
        await new WMTemplateStore().SaveAsync(canvas, root);
        var config = Path.Combine(root, canvas.ID, "config.json");
        Assert.Contains(canvas.ID, await File.ReadAllTextAsync(config));
        Assert.False(File.Exists(config + ".tmp"));
    }

    [Fact]
    public async Task InvalidNewCanvas_DoesNotCreateTemplateDirectory()
    {
        var canvas = SplitCanvas();
        canvas.Children.Add(new WMContainer { ID = "DUPLICATE" });
        canvas.Children.Add(new WMContainer { ID = "DUPLICATE" });
        var directory = Path.Combine(root, canvas.ID);

        await Assert.ThrowsAsync<WMTemplateValidationException>(() => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void Validator_ReportsCyclesInvalidTransformsAndResources()
    {
        var canvas = SplitCanvas();
        var rootContainer = new WMContainer { Path = "../outside.png" };
        rootContainer.Controls.Add(rootContainer);
        rootContainer.Transform = new WMTransform { ScaleX = double.NaN };
        canvas.Children.Add(rootContainer);

        var errors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.Contains(errors, error => error.Field == "Hierarchy" && error.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, error => error.Field == "Transform.ScaleX" && error.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, error => error.Field == "Path" && error.Severity == WMValidationSeverity.Error);
    }

    [Fact]
    public void Validator_TreatsMissingLogoAsWarning()
    {
        var canvas = SplitCanvas();
        var container = new WMContainer();
        container.Controls.Add(new WMLogo { Path = "missing.png" });
        canvas.Children.Add(container);

        var errors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.Contains(errors, error => error.ControlId != null && error.Severity == WMValidationSeverity.Warning);
        Assert.DoesNotContain(errors, error => error.Severity == WMValidationSeverity.Error);
    }

    [Fact]
    public void Validator_RejectsInvalidV2TypographyAndBackdropBlurValues()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = 2;
        var container = new WMContainer
        {
            BackgroundColor = "#FFFFFF80",
            ContainerProperties = new WMImage
            {
                EnableGaussianBlur = true,
                GaussianDeep = 61
            },
            Style = new WMStyle
            {
                Position = WMPosition.Absolute,
                Width = WMStyleLength.Percent(50),
                Height = WMStyleLength.Percent(25),
                Left = WMStyleLength.Percent(0),
                Top = WMStyleLength.Percent(0)
            }
        };
        container.Controls.Add(new WMText { LetterSpacing = 3.01 });
        canvas.Children.Add(container);

        var errors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.Contains(errors, error => error.Field == "LetterSpacing" && error.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, error => error.Field == "ContainerProperties.GaussianDeep" && error.Severity == WMValidationSeverity.Error);
    }

    [Fact]
    public void Validator_WarnsWhenOpaqueFillCoversV2BackdropBlur()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = 2;
        var container = new WMContainer
        {
            BackgroundColor = "#FFFFFFFF",
            ContainerProperties = new WMImage
            {
                EnableGaussianBlur = true,
                GaussianDeep = 12
            },
            Style = new WMStyle
            {
                Position = WMPosition.Absolute,
                Width = WMStyleLength.Percent(50),
                Height = WMStyleLength.Percent(25),
                Left = WMStyleLength.Percent(0),
                Top = WMStyleLength.Percent(0)
            }
        };
        canvas.Children.Add(container);

        var errors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.Contains(errors, error => error.Field == "BackgroundColor" && error.Severity == WMValidationSeverity.Warning);
    }

    [Fact]
    public void Validator_AcceptsMixedV2RootsAndRejectsStaleRootMetadata()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion;
        var text = Assert.IsType<WMText>(WMControlTree.Add(canvas, typeof(WMText), null));
        var logo = Assert.IsType<WMLogo>(WMControlTree.Add(canvas, typeof(WMLogo), null));
        logo.Path = string.Empty;

        var valid = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.DoesNotContain(valid, error => error.Severity == WMValidationSeverity.Error);

        logo.PNode = new WMPNode(text.PNode.SEQ, "0");
        var invalid = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));

        Assert.Contains(invalid, error => error.Field == "Hierarchy" && error.Severity == WMValidationSeverity.Error);
    }

    [Fact]
    public void Validator_RequiresV2PhotoInformationToBindCameraMetadata()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = 2;
        var container = new WMContainer
        {
            Style = new WMStyle
            {
                Position = WMPosition.Absolute,
                Width = WMStyleLength.Percent(80),
                Height = WMStyleLength.Percent(20),
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(10)
            }
        };
        var text = new WMText
        {
            Name = "曝光参数",
            Exifs = [new WMExifConfigInfo { Prefix = "F2.8 35mm 1/250S" }]
        };
        container.Controls.Add(text);
        canvas.Children.Add(container);

        var fixedValueErrors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));
        Assert.Contains(fixedValueErrors, error => error.Field == "Exifs" && error.Severity == WMValidationSeverity.Warning);

        text.Exifs = [new WMExifConfigInfo { Key = "FNumber", Prefix = "F" }];
        var metadataErrors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));
        Assert.DoesNotContain(metadataErrors, error => error.Field == "Exifs");
    }

    [Fact]
    public void Validator_EnforcesCollageInvariantsAndContainedPhotoViewBounds()
    {
        var valid = WMCollageTemplate.Create();
        var coverFrame = WMCollageTemplate.AddFrame(valid);
        var containFrame = WMCollageTemplate.AddFrame(valid);
        var containSlot = WMPosterAssetSlots.Find(valid, containFrame)!;
        containSlot.Fit = WMPosterAssetFit.Contain;
        containSlot.ContainedPhotoView = new WMContainedPhotoView(1.5, 0.5, 0.5);
        var label = Assert.IsType<WMText>(WMControlTree.Add(valid, typeof(WMText), null));
        label.Style.ZIndex = 1;

        Assert.Empty(WMTemplateValidator.Validate(valid, Path.Combine(root, valid.ID)));

        // Collage-level and frame-level errors
        var invalid = WMCollageTemplate.Create();
        var badFrame = WMCollageTemplate.AddFrame(invalid);
        var badSlot = WMPosterAssetSlots.Find(invalid, badFrame)!;
        invalid.CanvasSizing.Mode = WMCanvasSizingMode.FollowPrimary;
        invalid.PosterManifest.PrimaryAssetSlotId = badSlot.Id;
        badSlot.Purpose = WMPosterAssetPurpose.Graphic;
        badSlot.ContainedPhotoView = new WMContainedPhotoView(99, double.NaN, 0.5);
        badFrame.Style.ZIndex = 0;
        badFrame.Controls.Add(new WMText { PNode = new WMPNode(0, badFrame.ID), Exifs = [new WMExifConfigInfo { Prefix = "装饰" }] });
        var badDecorator = Assert.IsType<WMText>(WMControlTree.Add(invalid, typeof(WMText), null));
        badDecorator.Style.ZIndex = int.MinValue;

        var errors = WMTemplateValidator.Validate(invalid, Path.Combine(root, invalid.ID))
            .Where(error => error.Severity == WMValidationSeverity.Error)
            .ToArray();

        Assert.Contains(errors, error => error.Field == "CanvasSizing.Mode");
        Assert.Contains(errors, error => error.Field == "PosterManifest.PrimaryAssetSlotId");
        Assert.Contains(errors, error => error.Field == "PosterManifest.AssetSlots.IsCollageFrame");
        Assert.Contains(errors, error => error.Field == "PosterManifest.AssetSlots.Purpose");
        Assert.Contains(errors, error => error.Field == "PosterManifest.AssetSlots.ContainedPhotoView" && error.Message.Contains("缩放倍率"));
        Assert.Contains(errors, error => error.Field == "PosterManifest.AssetSlots.ContainedPhotoView" && error.Message.Contains("有限数值"));
        Assert.Contains(errors, error => error.ControlId == badDecorator.ID && error.Field == "Style.ZIndex");

        // Unshared frame container with wrong ZIndex and children
        var structural = WMCollageTemplate.Create();
        var frameWithChild = WMCollageTemplate.AddFrame(structural);
        frameWithChild.Style.ZIndex = 2;
        frameWithChild.Controls.Add(new WMText { PNode = new WMPNode(0, frameWithChild.ID), Exifs = [new WMExifConfigInfo { Prefix = "角标" }] });
        var structuralErrors = WMTemplateValidator.Validate(structural, Path.Combine(root, structural.ID))
            .Where(error => error.Severity == WMValidationSeverity.Error)
            .ToArray();
        Assert.Contains(structuralErrors, error => error.ControlId == frameWithChild.ID && error.Field == "Hierarchy");
        Assert.Contains(structuralErrors, error => error.ControlId == frameWithChild.ID && error.Field == "Style.ZIndex");

        // Warnings for Fill, unused ContainedPhotoView, border thickness, and outer frame
        var warned = WMCollageTemplate.Create();
        var warnedFrame = WMCollageTemplate.AddFrame(warned);
        var warnedSlot = WMPosterAssetSlots.Find(warned, warnedFrame)!;
        warnedSlot.Fit = WMPosterAssetFit.Fill;
        warnedSlot.ContainedPhotoView = new WMContainedPhotoView(1.2, 1.5, 0.5);
        warned.BorderThickness = new WMThickness(2);
        warned.FrameProperties.Enabled = true;

        var warnings = WMTemplateValidator.Validate(warned, Path.Combine(root, warned.ID))
            .Where(error => error.Severity == WMValidationSeverity.Warning)
            .ToArray();
        Assert.Contains(warnings, error => error.Field == "PosterManifest.AssetSlots.Fit");
        Assert.Contains(warnings, error => error.Field == "PosterManifest.AssetSlots.ContainedPhotoView" && error.Message.Contains("超出"));
        Assert.Contains(warnings, error => error.Field == "PosterManifest.AssetSlots.ContainedPhotoView" && error.Message.Contains("全部显示"));
        Assert.Contains(warnings, error => error.Field == "BorderThickness");
        Assert.Contains(warnings, error => error.Field == "FrameProperties.Enabled");
    }

    [Fact]
    public void Validator_RejectsInvalidKindAndCollageFrameOutsideCollage()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = 2;
        canvas.PosterManifest.Kind = (WMTemplateKind)99;
        var container = Assert.IsType<WMContainer>(WMControlTree.Add(canvas, typeof(WMContainer), null));
        WMPosterAssetSlots.Ensure(canvas, container, "照片").IsCollageFrame = true;

        var errors = WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID))
            .Where(error => error.Severity == WMValidationSeverity.Error)
            .ToArray();

        Assert.Contains(errors, error => error.Field == "PosterManifest.Kind");
        Assert.Contains(errors, error => error.Field == "PosterManifest.AssetSlots.IsCollageFrame");
        Assert.Contains(errors, error => error.ControlId == container.ID && error.Field == "Style.ZIndex");
    }

    [Fact]
    public void Validator_AcceptsOffsetBoundaries()
    {
        AssertTransformValid("Transform.OffsetXPercent", transform => transform.OffsetXPercent = -500);
        AssertTransformValid("Transform.OffsetXPercent", transform => transform.OffsetXPercent = 500);
        AssertTransformInvalid("Transform.OffsetXPercent", transform => transform.OffsetXPercent = -500.01);
        AssertTransformInvalid("Transform.OffsetXPercent", transform => transform.OffsetXPercent = 500.01);
        AssertTransformValid("Transform.OffsetYPercent", transform => transform.OffsetYPercent = -500);
        AssertTransformValid("Transform.OffsetYPercent", transform => transform.OffsetYPercent = 500);
        AssertTransformInvalid("Transform.OffsetYPercent", transform => transform.OffsetYPercent = -500.01);
        AssertTransformInvalid("Transform.OffsetYPercent", transform => transform.OffsetYPercent = 500.01);
    }

    [Fact]
    public void Validator_AcceptsScaleBoundaries()
    {
        AssertTransformValid("Transform.ScaleX", transform => transform.ScaleX = 0.05);
        AssertTransformValid("Transform.ScaleX", transform => transform.ScaleX = 20);
        AssertTransformInvalid("Transform.ScaleX", transform => transform.ScaleX = 0.049);
        AssertTransformInvalid("Transform.ScaleX", transform => transform.ScaleX = 20.01);
        AssertTransformValid("Transform.ScaleY", transform => transform.ScaleY = 0.05);
        AssertTransformValid("Transform.ScaleY", transform => transform.ScaleY = 20);
        AssertTransformInvalid("Transform.ScaleY", transform => transform.ScaleY = 0.049);
        AssertTransformInvalid("Transform.ScaleY", transform => transform.ScaleY = 20.01);
    }

    [Fact]
    public void Validator_AcceptsRotationLowerBoundaryAndRejectsExclusiveUpperBoundary()
    {
        AssertTransformValid("Transform.Rotation", transform => transform.Rotation = -180);
        AssertTransformValid("Transform.Rotation", transform => transform.Rotation = 179.999);
        AssertTransformInvalid("Transform.Rotation", transform => SetTransformField(transform, "rotation", 180));
    }

    [Fact]
    public void Validator_RejectsAllNonFiniteTransformValues()
    {
        foreach (var field in new[] { "offsetXPercent", "offsetYPercent", "scaleX", "scaleY", "rotation" })
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            AssertTransformInvalid($"Transform.{char.ToUpperInvariant(field[0])}{field[1..]}", transform => SetTransformField(transform, field, value));
    }

    [Fact]
    public async Task FailedReplacement_RemovesTemporaryFile()
    {
        var canvas = SplitCanvas();
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(Path.Combine(directory, "config.json"));
        var temporary = Path.Combine(directory, "config.json.tmp");

        await Assert.ThrowsAnyAsync<IOException>(() => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.True(Directory.Exists(Path.Combine(directory, "config.json")));
        Assert.False(File.Exists(temporary));
        Assert.Empty(Directory.EnumerateDirectories(root, $".{canvas.ID}.*.tmp"));
    }

    [Fact]
    public async Task UnsafeTemplateId_DoesNotWriteOutsideTemplatesRoot()
    {
        var canvas = SplitCanvas();
        canvas.ID = "../outside";

        await Assert.ThrowsAnyAsync<Exception>(() => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.False(Directory.Exists(Path.Combine(root, "..", "outside")));
    }

    [Fact]
    public async Task AbsoluteDraftResources_AreCopiedOnlyWhenSavingAndSerializedRelatively()
    {
        var sourceDirectory = Path.Combine(root, "sources");
        Directory.CreateDirectory(sourceDirectory);
        var defaultImage = Path.Combine(sourceDirectory, "default-source.jpg");
        var containerImage = Path.Combine(sourceDirectory, "container.png");
        var logoImage = Path.Combine(sourceDirectory, "logo.png");
        await File.WriteAllBytesAsync(defaultImage, [1, 2, 3]);
        await File.WriteAllBytesAsync(containerImage, [4, 5, 6]);
        await File.WriteAllBytesAsync(logoImage, [7, 8, 9]);

        var canvas = FixedWatermarkCanvas();
        canvas.Path = defaultImage;
        var container = new WMContainer { ID = "CONTAINER", PNode = new(0, "0"), Style = Absolute(0, 0, 50, 50), Path = containerImage };
        var logo = new WMLogo { ID = "LOGO", PNode = new(0, container.ID), Path = logoImage };
        container.Controls.Add(logo);
        canvas.Children.Add(container);
        var templateDirectory = Path.Combine(root, canvas.ID);

        Assert.False(Directory.Exists(templateDirectory));
        await new WMTemplateStore().SaveAsync(canvas, root);

        Assert.Equal(await File.ReadAllBytesAsync(defaultImage), await File.ReadAllBytesAsync(Path.Combine(templateDirectory, "default.jpg")));
        var persisted = Global.ReadConfigFromPath(Path.Combine(templateDirectory, "config.json"));
        var persistedContainer = Assert.IsType<WMContainer>(WMControlTree.Find(persisted, container.ID));
        var persistedLogo = Assert.IsType<WMLogo>(WMControlTree.Find(persisted, logo.ID));
        Assert.Same(persistedContainer, WMControlTree.FindParent(persisted, logo.ID));
        Assert.False(Path.IsPathRooted(persistedContainer.Path));
        Assert.False(Path.IsPathRooted(persistedLogo.Path));
        Assert.Equal(await File.ReadAllBytesAsync(containerImage), await File.ReadAllBytesAsync(Path.Combine(templateDirectory, persistedContainer.Path)));
        Assert.Equal(await File.ReadAllBytesAsync(logoImage), await File.ReadAllBytesAsync(Path.Combine(templateDirectory, persistedLogo.Path)));
        Assert.DoesNotContain(sourceDirectory, await File.ReadAllTextAsync(Path.Combine(templateDirectory, "config.json")));
        Assert.Equal(defaultImage, canvas.Path);
        Assert.Equal(containerImage, container.Path);
        Assert.Equal(logoImage, logo.Path);
    }

    [Fact]
    public async Task ReplacingThePrimaryImage_PreservesALayerUsingThePreviousDefaultAndPackagesTheNewDefault()
    {
        var canvas = FixedWatermarkCanvas();
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(directory);
        var previous = Path.Combine(directory, "default.jpg");
        var replacement = Path.Combine(directory, "other.jpg");
        await File.WriteAllBytesAsync(previous, [1, 2, 3]);
        await File.WriteAllBytesAsync(replacement, [4, 5, 6]);
        var container = new WMContainer { PNode = new(0, "0"), Style = Absolute(0, 0, 50, 50), Path = previous };
        var logo = new WMLogo { PNode = new(0, container.ID), Path = "default.jpg" };
        container.Controls.Add(logo);
        canvas.Children.Add(container);
        canvas.Path = replacement;

        var store = new WMTemplateStore();
        await store.SaveAsync(canvas, root);
        var path = Path.Combine(directory, "config.json");
        var reopened = await Watermark.Editor.WMTemplateDocument.LoadAsync(path);
        var savedContainer = Assert.IsType<WMContainer>(WMControlTree.Find(reopened, container.ID));
        var savedLogo = Assert.IsType<WMLogo>(WMControlTree.Find(reopened, logo.ID));
        Assert.Same(savedContainer, WMControlTree.FindParent(reopened, logo.ID));
        Assert.Equal([4, 5, 6], await File.ReadAllBytesAsync(reopened.Path));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(savedContainer.Path));
        Assert.Equal(savedContainer.Path, savedLogo.Path);
        Assert.NotEqual(reopened.Path, savedContainer.Path);
        Assert.Equal(replacement, canvas.Path);
        Assert.Equal(previous, container.Path);
        var config = await File.ReadAllTextAsync(path);
        await store.SaveAsync(reopened, root);
        Assert.Equal(config, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task FailedPublish_DoesNotCopyDraftResourcesIntoLiveTemplate()
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.jpg");
        await File.WriteAllBytesAsync(source, [1, 2, 3]);
        var canvas = SplitCanvas();
        canvas.Path = source;
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(Path.Combine(directory, "config.json"));

        await Assert.ThrowsAnyAsync<IOException>(() => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.True(Directory.Exists(Path.Combine(directory, "config.json")));
        Assert.False(File.Exists(Path.Combine(directory, "default.jpg")));
    }

    [Fact]
    public async Task MissingAbsoluteDraftResource_DoesNotReplaceExistingConfig()
    {
        var canvas = SplitCanvas();
        canvas.Children.Add(new WMContainer { ID = "CONTAINER", Path = Path.Combine(root, "missing.png") });
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(directory);
        var config = Path.Combine(directory, "config.json");
        await File.WriteAllTextAsync(config, "original");

        await Assert.ThrowsAsync<WMTemplateValidationException>(() => new WMTemplateStore().SaveAsync(canvas, root));

        Assert.Equal("original", await File.ReadAllTextAsync(config));
    }

    [Fact]
    public async Task EmptyCanvasPath_RemovesExistingDefaultImageOnlyOnSuccessfulSave()
    {
        var canvas = SplitCanvas();
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(directory);
        var defaultImage = Path.Combine(directory, "default.jpg");
        await File.WriteAllBytesAsync(defaultImage, [1, 2, 3]);

        await new WMTemplateStore().SaveAsync(canvas, root);

        Assert.False(File.Exists(defaultImage));
    }

    [Fact]
    public async Task NormalCanvas_EmptyRuntimePathPreservesConventionBasedDefaultImage()
    {
        var canvas = SplitCanvas();
        canvas.CanvasType = CanvasType.Normal;
        var directory = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(directory);
        var defaultImage = Path.Combine(directory, "default.jpg");
        await File.WriteAllBytesAsync(defaultImage, [1, 2, 3]);

        await new WMTemplateStore().SaveAsync(canvas, root);

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(defaultImage));
    }

    private static WMCanvas SplitCanvas() => new()
    {
        Name = "test",
        CanvasType = CanvasType.Split,
        CustomWidth = 1000,
        CustomHeight = 800
    };

    private static WMCanvas FixedWatermarkCanvas() => new()
    {
        Name = "test",
        LayoutSchemaVersion = WMLayoutMigration.V2SchemaVersion,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1000, ReferenceHeight = 800 },
        PosterManifest = new WMPosterTemplateManifest { Kind = WMTemplateKind.Watermark }
    };

    private static WMStyle Absolute(double left, double top, double width, double height) => new()
    {
        Position = WMPosition.Absolute, Left = WMStyleLength.Percent(left), Top = WMStyleLength.Percent(top),
        Width = WMStyleLength.Percent(width), Height = WMStyleLength.Percent(height)
    };

    private void AssertTransformValid(string field, Action<WMTransform> configure)
    {
        var errors = TransformErrors(configure);
        Assert.DoesNotContain(errors, error => error.Field == field);
    }

    private void AssertTransformInvalid(string field, Action<WMTransform> configure)
    {
        var errors = TransformErrors(configure);
        Assert.Contains(errors, error => error.Field == field && error.Severity == WMValidationSeverity.Error);
    }

    private IReadOnlyList<WMTemplateValidationError> TransformErrors(Action<WMTransform> configure)
    {
        var canvas = SplitCanvas();
        var container = new WMContainer { Transform = new WMTransform() };
        configure(container.Transform);
        canvas.Children.Add(container);
        return WMTemplateValidator.Validate(canvas, Path.Combine(root, canvas.ID));
    }

    private static void SetTransformField(WMTransform transform, string fieldName, double value) =>
        typeof(WMTransform).GetField(fieldName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(transform, value);

    [Fact]
    public void Validator_ValidatesNewVisualFields_AndSkipsDecorativeMetadataWarning()
    {
        var canvas = SplitCanvas();
        canvas.LayoutSchemaVersion = WMLayoutMigration.V2SchemaVersion;
        canvas.CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1000, ReferenceHeight = 800 };
        var dir = Path.Combine(root, canvas.ID);
        Directory.CreateDirectory(dir);
        canvas.PrimaryViewport = new WMPrimaryViewport { Left = 5, Top = 5, Width = 0, Height = 50 };
        var container = new WMContainer
        {
            ID = "C1",
            PNode = new WMPNode(0, "0"),
            Style = Absolute(0, 0, 50, 50),
            BackgroundGradient = new WMGradientFill { Stops = [new WMGradientStop { Offset = 0.5, Color = "#000000FF" }] },
            Border = new WMContainerBorder { Width = 40, Color = "#000000FF" },
            GeneratedGraphic = new WMGeneratedGraphic { Kind = WMGeneratedGraphicKind.CalendarGrid, Year = 1800, Month = 13 }
        };
        container.Style.Opacity = 1.5;
        var decorative = new WMText
        {
            ID = "T1",
            Name = "拍摄时间装饰",
            PNode = new WMPNode(1, "0"),
            Style = Absolute(0, 0, 30, 10),
            IsDecorative = true,
            LineHeight = 0.1,
            Exifs = [new WMExifConfigInfo { Value = "2026" }]
        };
        canvas.Children.AddRange([container, decorative]);

        var errors = WMTemplateValidator.Validate(canvas, dir);
        Assert.Contains(errors, e => e.Field == "PrimaryViewport" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "PrimaryViewport.Width" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "BackgroundGradient.Stops" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "Border.Width" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "GeneratedGraphic.Year" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "GeneratedGraphic.Month" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "opacity" && e.Severity == WMValidationSeverity.Error);
        Assert.Contains(errors, e => e.Field == "LineHeight" && e.Severity == WMValidationSeverity.Error);
        Assert.DoesNotContain(errors, e => e.ControlId == "T1" && e.Field == "Exifs");
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}

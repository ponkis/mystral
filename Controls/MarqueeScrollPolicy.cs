namespace Mystral.Controls;

internal readonly record struct MarqueeScrollPlan(
    bool IsScrollable,
    double FullTextWidth,
    double ViewportWidth,
    double LoopGap,
    double CycleDistance,
    double CruiseSpeed,
    double RampDurationSeconds,
    double ScrollDurationSeconds,
    double FadeWidth,
    double FadeFraction)
{
    public static readonly MarqueeScrollPlan Empty = new(
        IsScrollable: false,
        FullTextWidth: 0,
        ViewportWidth: 0,
        LoopGap: 0,
        CycleDistance: 0,
        CruiseSpeed: 0,
        RampDurationSeconds: 0,
        ScrollDurationSeconds: 0,
        FadeWidth: 0,
        FadeFraction: 0);
}

internal readonly record struct MarqueeEdgeFade(
    double LeftEdgeAlpha,
    double RightEdgeAlpha,
    double FadeFraction);

internal readonly record struct MarqueeReturnPlan(
    double StartOffset,
    double TargetOffset,
    double DurationSeconds);

internal static class MarqueeScrollPolicy
{
    internal const double OverflowTolerance = 0.5;
    internal const double DefaultBaseScrollSpeed = 40.0;
    internal const double ReferenceFontSize = 14.0;
    internal const double MinFontSpeedScale = 0.9;
    internal const double MaxFontSpeedScale = 1.45;
    internal const double LoopGapFontMultiplier = 2.5;
    internal const double MinLoopGap = 28.0;
    internal const double MaxLoopGap = 64.0;
    internal const double MinFadeWidth = 8.0;
    internal const double MaxFadeWidth = 26.0;
    internal const double MaxSingleEdgeFadeRatio = 0.22;
    internal const double RampDurationSeconds = 0.28;
    internal const double ReturnSpeedMultiplier = 4.0;
    internal const double MinReturnDurationSeconds = 0.18;
    internal const double MaxReturnDurationSeconds = 0.34;
    internal const double SettleTolerance = 0.5;

    internal static readonly TimeSpan DefaultHoverDelay = TimeSpan.FromSeconds(1.5);
    internal static readonly TimeSpan DefaultLoopPause = TimeSpan.FromSeconds(1.25);

    internal static bool IsTruncated(double fullTextWidth, double viewportWidth)
    {
        return double.IsFinite(fullTextWidth)
               && double.IsFinite(viewportWidth)
               && fullTextWidth > 0
               && viewportWidth > 0
               && fullTextWidth > viewportWidth + OverflowTolerance;
    }

    internal static double ComputeLoopGap(double fontSize)
    {
        var safeFontSize = NormalizeFontSize(fontSize);
        return Math.Round(Math.Clamp(safeFontSize * LoopGapFontMultiplier, MinLoopGap, MaxLoopGap));
    }

    internal static double ComputeEffectiveSpeed(double configuredSpeed, double fontSize)
    {
        if (double.IsFinite(configuredSpeed) && configuredSpeed > 0)
        {
            return configuredSpeed;
        }

        var safeFontSize = NormalizeFontSize(fontSize);
        var scale = Math.Clamp(safeFontSize / ReferenceFontSize, MinFontSpeedScale, MaxFontSpeedScale);
        return DefaultBaseScrollSpeed * scale;
    }

    internal static double ComputeFadeWidth(double viewportWidth, double fontSize)
    {
        if (!double.IsFinite(viewportWidth) || viewportWidth <= 0)
        {
            return 0;
        }

        var safeFontSize = NormalizeFontSize(fontSize);
        var preferred = Math.Clamp(
            Math.Min(viewportWidth * 0.14, safeFontSize * 1.35),
            MinFadeWidth,
            MaxFadeWidth);
        return Math.Min(preferred, viewportWidth * MaxSingleEdgeFadeRatio);
    }

    internal static MarqueeScrollPlan CreatePlan(
        double fullTextWidth,
        double viewportWidth,
        double fontSize,
        double configuredSpeed = 0)
    {
        if (!IsTruncated(fullTextWidth, viewportWidth))
        {
            return MarqueeScrollPlan.Empty;
        }

        var loopGap = ComputeLoopGap(fontSize);
        var cycleDistance = fullTextWidth + loopGap;
        var cruiseSpeed = ComputeEffectiveSpeed(configuredSpeed, fontSize);
        var cruiseDuration = cycleDistance / cruiseSpeed;
        var rampDuration = Math.Min(RampDurationSeconds, cruiseDuration * 0.4);
        var scrollDuration = cruiseDuration + rampDuration;
        var fadeWidth = ComputeFadeWidth(viewportWidth, fontSize);
        var fadeFraction = Math.Clamp(fadeWidth / viewportWidth, 0.0, MaxSingleEdgeFadeRatio);

        return new MarqueeScrollPlan(
            IsScrollable: true,
            FullTextWidth: fullTextWidth,
            ViewportWidth: viewportWidth,
            LoopGap: loopGap,
            CycleDistance: cycleDistance,
            CruiseSpeed: cruiseSpeed,
            RampDurationSeconds: rampDuration,
            ScrollDurationSeconds: scrollDuration,
            FadeWidth: fadeWidth,
            FadeFraction: fadeFraction);
    }

    internal static double EvaluateLoopOffset(MarqueeScrollPlan plan, double elapsedSeconds)
    {
        if (!plan.IsScrollable || plan.ScrollDurationSeconds <= 0 || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0)
        {
            return 0;
        }

        if (elapsedSeconds >= plan.ScrollDurationSeconds)
        {
            return plan.CycleDistance;
        }

        var u = elapsedSeconds / plan.ScrollDurationSeconds;
        var r = Math.Clamp(plan.RampDurationSeconds / plan.ScrollDurationSeconds, 0.0, 0.5);

        double progress;
        if (r <= 1e-6)
        {
            progress = u;
        }
        else if (u <= r)
        {
            progress = (u * u) / (2.0 * r * (1.0 - r));
        }
        else if (u < 1.0 - r)
        {
            progress = (u - (0.5 * r)) / (1.0 - r);
        }
        else
        {
            var remaining = 1.0 - u;
            progress = 1.0 - ((remaining * remaining) / (2.0 * r * (1.0 - r)));
        }

        return Math.Clamp(progress, 0.0, 1.0) * plan.CycleDistance;
    }

    internal static MarqueeEdgeFade EvaluateEdgeFade(MarqueeScrollPlan plan, double offset)
    {
        if (!plan.IsScrollable || plan.FadeFraction <= 0)
        {
            return new MarqueeEdgeFade(1.0, 1.0, 0.0);
        }

        var clampedOffset = double.IsFinite(offset)
            ? Math.Clamp(offset, 0.0, plan.CycleDistance)
            : 0.0;
        var edgeProximity = Math.Min(clampedOffset, plan.CycleDistance - clampedOffset);
        var leftFadeStrength = plan.FadeWidth > 0
            ? Math.Clamp(edgeProximity / plan.FadeWidth, 0.0, 1.0)
            : 0.0;

        return new MarqueeEdgeFade(
            LeftEdgeAlpha: 1.0 - leftFadeStrength,
            RightEdgeAlpha: 0.0,
            FadeFraction: plan.FadeFraction);
    }

    internal static MarqueeReturnPlan CreateReturnPlan(MarqueeScrollPlan plan, double currentOffset)
    {
        if (!plan.IsScrollable || plan.CycleDistance <= 0 || !double.IsFinite(currentOffset))
        {
            return new MarqueeReturnPlan(0, 0, 0);
        }

        var normalized = currentOffset % plan.CycleDistance;
        if (normalized < 0)
        {
            normalized += plan.CycleDistance;
        }

        var remainingToWrap = plan.CycleDistance - normalized;
        if (normalized <= SettleTolerance || remainingToWrap <= SettleTolerance)
        {
            return new MarqueeReturnPlan(0, 0, 0);
        }

        var wrapForward = remainingToWrap < normalized;
        var targetOffset = wrapForward ? plan.CycleDistance : 0.0;
        var distance = wrapForward ? remainingToWrap : normalized;
        var returnSpeed = Math.Max(1.0, plan.CruiseSpeed * ReturnSpeedMultiplier);
        var duration = Math.Clamp(distance / returnSpeed, MinReturnDurationSeconds, MaxReturnDurationSeconds);

        return new MarqueeReturnPlan(normalized, targetOffset, duration);
    }

    internal static double EvaluateReturnOffset(MarqueeReturnPlan plan, double elapsedSeconds)
    {
        if (plan.DurationSeconds <= 0 || !double.IsFinite(elapsedSeconds) || elapsedSeconds >= plan.DurationSeconds)
        {
            return plan.TargetOffset;
        }

        if (elapsedSeconds <= 0)
        {
            return plan.StartOffset;
        }

        var t = elapsedSeconds / plan.DurationSeconds;
        var inverse = 1.0 - t;
        var eased = 1.0 - (inverse * inverse * inverse);
        return plan.StartOffset + ((plan.TargetOffset - plan.StartOffset) * eased);
    }

    private static double NormalizeFontSize(double fontSize)
    {
        return double.IsFinite(fontSize) && fontSize > 0 ? fontSize : 12.0;
    }
}

namespace FloatingIsland.Core.LocalSend;

public sealed record TrustEvaluationResult(
    IncomingTrustDecision Decision,
    DeviceTrustTier EffectiveTier,
    bool DowngradedForUnverifiedTls);

public static class LocalSendTrustPolicy
{
    public static TrustEvaluationResult Evaluate(
        NetworkTrustLevel network,
        bool onlyAcceptTrustedOnPrivate,
        bool autoAcceptMyDevices,
        DeviceTrustTier storedTier,
        bool isTlsVerified,
        bool isTemporaryAllowNewActive)
    {
        bool downgraded = storedTier != DeviceTrustTier.Unknown && !isTlsVerified;
        var effectiveTier = isTlsVerified ? storedTier : DeviceTrustTier.Unknown;

        if (effectiveTier == DeviceTrustTier.MyDevice)
        {
            return new TrustEvaluationResult(
                autoAcceptMyDevices ? IncomingTrustDecision.AutoAcceptMyDevice : IncomingTrustDecision.Prompt,
                effectiveTier,
                DowngradedForUnverifiedTls: false);
        }

        if (effectiveTier == DeviceTrustTier.Trusted)
        {
            // Trusted devices never auto-accept and bypass Public/trusted-only blocking.
            return new TrustEvaluationResult(
                IncomingTrustDecision.Prompt,
                effectiveTier,
                DowngradedForUnverifiedTls: false);
        }

        // Unknown network falls back to Private per spec.
        bool isPublic = network == NetworkTrustLevel.Public;
        bool shouldBlock = (isPublic || onlyAcceptTrustedOnPrivate) && !isTemporaryAllowNewActive;

        return new TrustEvaluationResult(
            shouldBlock ? IncomingTrustDecision.BlockUnknown : IncomingTrustDecision.Prompt,
            DeviceTrustTier.Unknown,
            downgraded);
    }
}

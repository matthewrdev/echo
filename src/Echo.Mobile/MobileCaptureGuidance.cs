using Echo.Features;
using Echo.Lines;
using Echo.Geometry;
using Echo.Matching;
using Echo.Models;

namespace Echo.Mobile;

// One instance per camera, called serially. Only the last saved photo is retained.
public sealed class MobileCaptureGuidance
{
    private readonly IFeatureMatcher matcher;
    private readonly ILineDetector lines;
    private readonly Queue<MobileGuidanceReference> references = new();
    private readonly Settings settings = new() { MatchRatioThreshold = 0.75, MatchDistanceThreshold = 0.8 };
    private long sequence;
    private int overlappingFrames;

    public MobileCaptureGuidance(IFeatureMatcher matcher, ILineDetector lines)
    {
        this.matcher = matcher;
        this.lines = lines;
    }

    public MobileGuidanceResult Analyze(ReadOnlySpan<byte> gray, int width, int height, bool saveReference, CancellationToken cancellation)
    {
        var invalidSize = width is < 32 or > 640 || height is < 32 or > 640 || gray.Length != width * height;
        if (invalidSize)
        {
            throw new ArgumentException("Guidance needs a grayscale frame between 32 and 640 pixels per side.");
        }

        var pixels = new float[gray.Length];
        for (var index = 0; index < pixels.Length; index++)
        {
            pixels[index] = gray[index] / 255f;
        }

        var id = (++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var features = new FeatureSet
        {
            ImageId = id,
            Features = ScaleSpaceFeatures.Detect(pixels, width, height, 500, cancellation, backend: ComputeBackend.Cpu),
            Lines = lines.Detect(pixels, width, height, 100, 12, cancellation, new LineDetectionOptions { SplitRegions = true }).ToList()
        };
        var photo = new Photo { Id = id, Width = width, Height = height };
        var result = new MobileGuidanceResult
        {
            FeatureCount = features.Features.Count
        };
        if (references.Count == 0)
        {
            result.State = "first";
        }
        else if (features.Features.Count < 20)
        {
            result.State = "detail";
            result.Prompt = "More surface detail or light needed.";
            overlappingFrames = 0;
        }
        else if (references.Count > 0)
        {
            Compare(features, photo, result, cancellation);
        }

        if (saveReference)
        {
            references.Enqueue(new MobileGuidanceReference { Features = features, Photo = photo });
            overlappingFrames = 0;
            while (references.Count > 1)
            {
                references.Dequeue();
            }
        }

        return result;
    }

    private void Compare(FeatureSet features, Photo photo, MobileGuidanceResult result, CancellationToken cancellation)
    {
        List<Match> best = [];
        List<LineMatch> bestLines = [];
        var stationary = false;
        MobileGuidanceReference? bestReference = null;
        foreach (var reference in references.Reverse())
        {
            var pair = matcher.Match(reference.Features, features, settings, cancellation);
            var spread = Coverage(pair.Matches, photo.Width, photo.Height);
            var motion = pair.Matches.Select(match => Math.Sqrt(
                Math.Pow(match.A[0] / reference.Photo.Width - match.B[0] / photo.Width, 2)
                + Math.Pow(match.A[1] / reference.Photo.Height - match.B[1] / photo.Height, 2))).Order().ToList();
            var enoughMatches = motion.Count >= 25 && spread >= 4;
            var consistent = enoughMatches && motion[(motion.Count - 1) * 9 / 10] < 0.018;
            var referenceFraction = (double)motion.Count / Math.Max(1, reference.Features.Features.Count);
            var nearIdentical = consistent && referenceFraction >= 0.35;
            if (nearIdentical)
            {
                stationary = true;
                best = pair.Matches;
                bestReference = reference;
                bestLines = pair.LineMatches;
                result.CandidateCount = pair.Matches.Count;
                break;
            }

            result.CandidateCount = pair.Matches.Count;
            // Preview pixels have rounding and resampling error independent of sensor resolution.
            // Keep reconstruction's stricter verification and serialized artifacts unchanged.
            var estimate = FundamentalMatrixEstimator.Estimate(pair.Matches, 1.0, cancellation, backend: ComputeBackend.Cpu);
            var verified = estimate?.Inliers ?? [];
            var inlierRatio = (double)verified.Count / Math.Max(1, pair.Matches.Count);
            if (inlierRatio >= 0.5 && verified.Count > best.Count)
            {
                best = verified;
                bestReference = reference;
                bestLines = pair.LineMatches;
            }
        }

        var coverage = Coverage(best, photo.Width, photo.Height);
        var referenceCoverage = bestReference == null ? 0 : Coverage(best.Select(match => new Match { B = match.A }).ToList(),
            bestReference.Photo.Width, bestReference.Photo.Height);
        var availableFeatures = Math.Min(features.Features.Count, bestReference?.Features.Features.Count ?? 0);
        var requiredMatches = Math.Clamp((int)Math.Ceiling(availableFeatures * 0.08), 12, 24);
        result.VerifiedCount = best.Count;
        result.CoveredCells = coverage;
        var reliableOverlap = best.Count >= requiredMatches && coverage >= 4 && referenceCoverage >= 4;
        if (stationary)
        {
            result.State = "move";
            result.Prompt = "Move sideways for a new angle.";
            overlappingFrames = 0;
        }
        else if (reliableOverlap)
        {
            overlappingFrames++;
            result.State = overlappingFrames >= 2 ? "overlap" : "checking";
            result.Prompt = overlappingFrames >= 2 ? "Good overlap. Capture next." : "Checking overlap…";
        }
        else
        {
            result.State = "uncertain";
            result.Prompt = "Keep more of the last photo in frame.";
            overlappingFrames = 0;
        }

        if (result.State is "move" or "overlap")
        {
            result.MatchCount = best.Count;
            var available = Math.Max(40, Math.Min(features.Features.Count, bestReference?.Features.Features.Count ?? 0));
            result.MatchQuality = Math.Clamp(0.5 + 0.3 * best.Count / available + 0.2 * coverage / 9.0, 0, 1);
            if (bestReference != null)
            {
                result.Correspondences = MobileGuidanceCorrespondenceSelector.Select(best, bestReference.Photo.Width,
                    bestReference.Photo.Height, photo.Width, photo.Height);
                result.Warp = MobileGhostAlignment.Estimate(best, bestReference.Photo.Width, bestReference.Photo.Height,
                    photo.Width, photo.Height, new Random(419), cancellation);
                result.Lines = MobileGuidanceLineVerifier.Verify(bestLines, result.Warp, bestReference.Photo.Width,
                    bestReference.Photo.Height, photo.Width, photo.Height);
            }

        }
    }

    private int Coverage(List<Match> matches, int width, int height)
    {
        return matches.Select(match => Math.Clamp((int)(match.B[0] * 3 / width), 0, 2)
            + 3 * Math.Clamp((int)(match.B[1] * 3 / height), 0, 2)).Distinct().Count();
    }
}

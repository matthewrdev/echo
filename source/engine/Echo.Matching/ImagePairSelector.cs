using Echo.Models;
using Echo.Geometry;

namespace Echo.Matching;

/// <summary>Selects candidate photo overlaps before expensive descriptor matching.</summary>
public sealed class ImagePairSelector : IImagePairSelector
{
    public ImagePairSelector()
    {
    }

    public IReadOnlyList<PhotoLink> Select(ProjectData project, IReadOnlyList<Photo> images, IReadOnlyDictionary<string, string> featureUnits)
    {
        var wanted = new Dictionary<string, PhotoLink>();
        var indices = new Dictionary<string, int>(images.Count, StringComparer.Ordinal);
        for (var index = 0; index < images.Count; index++)
        {
            indices.Add(images[index].Id, index);
        }

        void AddPair(string leftImageId, string rightImageId, string reason, CapturePairCandidate? evidence = null)
        {
            if (string.CompareOrdinal(leftImageId, rightImageId) > 0)
            {
                var temporary = leftImageId;
                leftImageId = rightImageId;
                rightImageId = temporary;
            }

            var availablePair = leftImageId != rightImageId
                && featureUnits.ContainsKey(leftImageId)
                && featureUnits.ContainsKey(rightImageId);
            if (availablePair)
            {
                var key = leftImageId + ":" + rightImageId;
                if (!wanted.TryGetValue(key, out var link))
                {
                    link = new PhotoLink
                    {
                        A = leftImageId,
                        B = rightImageId,
                        SequenceGap = Math.Abs(indices[leftImageId] - indices[rightImageId]),
                        DistanceMetres = evidence?.Distance,
                        OverlapScore = evidence?.OverlapScore
                    };
                    wanted.Add(key, link);
                }

                if (!link.Reasons.Contains(reason))
                {
                    link.Reasons.Add(reason);
                }
            }
        }

        var settings = project.Settings;
        var spatial = settings.GpsPairNeighbours > 0 || settings.FrustumPairNeighbours > 0;
        var smart = spatial && !settings.MatchAllPairs;
        var fallback = new bool[images.Count];
        if (smart)
        {
            var priors = CapturePriors(project, images);
            var enabled = images.Select(photo => featureUnits.ContainsKey(photo.Id)).ToArray();
            var ranges = new CaptureRangeIndex(priors, enabled, settings.FrustumPairNeighbours > 0);
            var workers = Echo.Resources.ResourceSizing.Workers(images.Count, minimumItems: 32,
                bytesPerWorker: 64L * images.Count, availableBytes: Echo.Resources.ResourceSizing.AvailableHostBytes() / 8);
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers };
            var choices = new List<SpatialPairChoice>?[Math.Min(images.Count, workers * 16)];
            for (var start = 0; start < images.Count; start += choices.Length)
            {
                var count = Math.Min(choices.Length, images.Count - start);
                Parallel.For(0, count, options, () => new List<CapturePairCandidate>(), (slot, _, candidates) =>
                {
                    var index = start + slot;
                    var selected = choices[slot] ??= [];
                    selected.Clear();
                    if (enabled[index])
                    {
                        fallback[index] = !CollectCandidates(index, images, priors, ranges, settings, candidates);
                        SelectSpatial(settings, priors, candidates, (candidate, reason) =>
                            selected.Add(new SpatialPairChoice(candidate, reason)));
                    }

                    return candidates;
                }, _ => { });

                // The first direction supplies the evidence and determines reason order.
                for (var slot = 0; slot < count; slot++)
                {
                    foreach (var choice in choices[slot]!)
                    {
                        AddPair(images[start + slot].Id, choice.Candidate.ImageId, choice.Reason, choice.Candidate);
                    }
                }
            }

            if (settings.FrustumPairNeighbours > 0)
            {
                FilterShortlist(wanted, indices, priors, settings.PairSearchDistance);
            }
        }

        for (var index = 0; index < images.Count; index++)
        {
            var end = settings.MatchAllPairs ? images.Count : Math.Min(images.Count, index + 1 + settings.PairWindow);
            for (var other = index + 1; other < end; other++)
            {
                var needsSequence = !smart || fallback[index] || fallback[other];
                if (needsSequence)
                {
                    AddPair(images[index].Id, images[other].Id, settings.MatchAllPairs ? "exhaustive" : "sequence");
                }
            }
        }

        foreach (var hint in project.Hints)
        {
            var requestedPair = hint.Enabled && hint.Type is "overlap" or "tie" && hint.OtherImageId != null;
            if (requestedPair)
            {
                AddPair(hint.ImageId, hint.OtherImageId!, hint.Type);
            }
        }

        var result = new PhotoLink[wanted.Count];
        wanted.Values.CopyTo(result, 0);
        return result;
    }

    private void FilterShortlist(Dictionary<string, PhotoLink> wanted, Dictionary<string, int> indices,
        CapturePrior[] priors, double configuredDepth)
    {
        // Filter after ranking so weak views cannot refill a rejected GPS or cross-pass slot.
        // Explicit links are added later and missing poses retain their normal fallback.
        var baselines = wanted.Values.Where(link => link.OverlapScore.HasValue)
            .Select(link => link.DistanceMetres!.Value).Order().ToArray();
        if (baselines.Length == 0)
        {
            return;
        }

        // A median keeps distant outliers from setting the scale for the entire survey.
        var typicalBaseline = baselines[baselines.Length / 2];
        foreach (var entry in wanted)
        {
            var link = entry.Value;
            if (!link.OverlapScore.HasValue)
            {
                continue;
            }

            var left = priors[indices[link.A]].Frustum!;
            var right = priors[indices[link.B]].Frustum!;
            // In Auto, allow the narrower view to span five typical baselines at its far plane.
            var halfRatio = Math.Min(Math.Min(left.HalfWidthRatio, left.HalfHeightRatio),
                Math.Min(right.HalfWidthRatio, right.HalfHeightRatio));
            var scale = Math.Max(typicalBaseline, left.Uncertainty + right.Uncertainty);
            var depth = configuredDepth > 0 ? configuredDepth : 2.5 * scale / halfRatio;
            const double maximumAngleDegrees = 80;
            const int minimumSharedSamples = 3;
            var divergent = left.Forward.Dot(right.Forward) < Math.Cos(maximumAngleDegrees * Math.PI / 180);
            if (divergent || FrustumOverlap.SharedSamples(left, right, depth) < minimumSharedSamples)
            {
                wanted.Remove(entry.Key);
            }
        }
    }

    private CapturePrior[] CapturePriors(ProjectData project, IReadOnlyList<Photo> images)
    {
        var hints = new Dictionary<string, CapturePrior>(StringComparer.Ordinal);
        foreach (var photo in images)
        {
            hints[photo.Id] = new CapturePrior(photo.Gps, photo.Attitude, default, null);
        }

        foreach (var hint in project.Hints)
        {
            var cameraHint = hint.Enabled && hint.Type == "camera";
            if (cameraHint && hints.TryGetValue(hint.ImageId, out var prior))
            {
                hints[hint.ImageId] = new CapturePrior(hint.Position ?? prior.Position,
                    hint.Attitude ?? prior.Attitude, default, null);
            }
        }

        var priors = new CapturePrior[images.Count];
        // Choose a stable local frame even when photos are imported in a different order.
        var origin = hints.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Value.Position).FirstOrDefault(position => position != null);
        for (var index = 0; index < images.Count; index++)
        {
            var photo = images[index];
            var prior = hints[photo.Id];
            var position = prior.Position;
            var attitude = prior.Attitude;
            var centre = position == null ? default : CameraGeometry.ToLocal(position, origin!);
            priors[index] = new CapturePrior(position, attitude, centre, null);
        }

        var searchDistance = PairSearchDistanceEstimator.Resolve(project.Settings.PairSearchDistance, images, priors);
        for (var index = 0; index < images.Count; index++)
        {
            var photo = images[index];
            var prior = priors[index];
            var position = prior.Position;
            var attitude = prior.Attitude;
            var centre = prior.Centre;
            CaptureFrustum? frustum = null;
            var located = position?.Altitude != null && attitude != null;
            var validIntrinsics = photo.Width > 0 && photo.Height > 0 && photo.FocalPixels > 0;
            if (located && validIntrinsics)
            {
                frustum = new CaptureFrustum(centre, CameraGeometry.AttitudeRotation(attitude!),
                    photo.Width / (2 * photo.FocalPixels), photo.Height / (2 * photo.FocalPixels),
                    searchDistance, position!.UncertaintyMetres);
            }

            priors[index] = new CapturePrior(position, attitude, centre, frustum);
        }

        return priors;
    }

    private bool CollectCandidates(int index, IReadOnlyList<Photo> images, CapturePrior[] priors,
        CaptureRangeIndex ranges, Settings settings, List<CapturePairCandidate> candidates)
    {
        candidates.Clear();
        var source = priors[index];
        if (source.Position == null)
        {
            return false;
        }

        var neighbours = ranges.Candidates(source, out var hasSpatialEvidence);
        foreach (var other in neighbours)
        {
            var target = priors[other];
            if (other == index)
            {
                continue;
            }

            var candidate = SpatialPairRanking.Evaluate(source, target, other, images[other].Id, settings.FrustumPairNeighbours > 0);
            var usable = candidate.OverlapScore.HasValue || settings.GpsPairNeighbours > 0;
            hasSpatialEvidence |= usable;
            // A known disjoint view must not re-enter through GPS or sequence.
            if (usable && candidate.OverlapScore != 0)
            {
                candidates.Add(candidate);
            }
        }

        return hasSpatialEvidence;
    }

    private void SelectSpatial(Settings settings, CapturePrior[] priors, List<CapturePairCandidate> candidates,
        Action<CapturePairCandidate, string> add)
    {
        var views = settings.FrustumPairNeighbours;
        if (views > 0)
        {
            candidates.Sort(SpatialPairRanking.CompareOverlap);
            var selected = new List<CapturePrior>(views);
            var chosen = new HashSet<int>();
            // Protect the strongest overlap first, then reserve up to half the
            // remaining shortlist for other elevations and camera tilts.
            void TakeViews(int limit, bool crossPassOnly, bool allowRepeats)
            {
                foreach (var candidate in candidates)
                {
                    if (selected.Count >= limit || candidate.ViewPriority <= 0)
                    {
                        break;
                    }

                    var skipPass = crossPassOnly && !candidate.DifferentElevationOrTilt;
                    if (skipPass || chosen.Contains(candidate.ImageIndex))
                    {
                        continue;
                    }

                    var prior = priors[candidate.ImageIndex];
                    if (!allowRepeats && SpatialPairRanking.RepeatsView(prior, selected))
                    {
                        continue;
                    }

                    selected.Add(prior);
                    chosen.Add(candidate.ImageIndex);
                    add(candidate, "frustum");
                    if (candidate.DifferentElevationOrTilt)
                    {
                        add(candidate, "crossPass");
                    }
                }
            }

            TakeViews(1, false, false);
            TakeViews(1 + views / 2, true, false);
            TakeViews(views, false, false);
            TakeViews(views, false, true);
        }

        if (settings.GpsPairNeighbours > 0)
        {
            candidates.Sort(SpatialPairRanking.CompareDistance);
            var count = Math.Min(settings.GpsPairNeighbours, candidates.Count);
            for (var index = 0; index < count; index++)
            {
                add(candidates[index], "gps");
            }
        }
    }
}

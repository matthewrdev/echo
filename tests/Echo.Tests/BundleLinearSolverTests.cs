using Echo.Geometry;
using Echo.Models;
using Echo.Optimization;

namespace Echo.Tests;

public sealed class BundleLinearSolverTests
{
    private readonly IBundleLinearSolver solver;
    private readonly ManagedBundleLinearSolver managed;

    public BundleLinearSolverTests(IBundleLinearSolver solver, ManagedBundleLinearSolver managed)
    {
        this.solver = solver;
        this.managed = managed;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Rejected bundle steps restore camera parameters and points to the last accepted state", () =>
        {
            var camera = new CameraPose { Centre = [1, 2, 3], Rotation = [1, 0, 0, 0, 1, 0, 0, 0, 1], FocalPixels = 500 };
            var scene = new ReconstructionScene { Cameras = [camera] };
            Photo[] photos = [new Photo { FocalPixels = 500 }];
            var layout = new BundleParameterLayout(scene, photos, hasPreciseReference: false, controlCount: 1, calibrate: false);
            var track = new Track { Point = new V3(1, 2, 5) };
            var block = new PointBlock(track, layout.CameraIndices, layout.FocalIndices, layout.RadialIndex, layout.Dimension, new int[layout.Count]);
            block.Inverse[0] = 1;
            block.B[0] = 0.5;
            var step = new BundleStep(scene.Cameras, [track]);
            double[] delta = [1, 0, 0, 0, 0.01, 0, 0.02];
            step.Apply(layout, photos, [block], delta);
            var accepted = new CameraState(camera);
            var point = track.Point;
            step.Apply(layout, photos, [block], delta);
            Check(camera.Centre[0] != accepted.Centre[0] && camera.Rotation[0] != accepted.Rotation[0], "Expected a pose change");
            Check(camera.FocalPixels != accepted.FocalPixels && track.Point.X != point.X, "Expected focal and point changes");
            step.Restore();
            Check(new CameraState(camera) == accepted, "Rejected camera state was retained");
            Check(track.Point.Equals(point), "Rejected point state was retained");
        });
        tests.Run("Prepared cameras preserve rotated projection derivatives and focal fallback", () =>
        {
            var photo = new Photo { Width = 1000, Height = 800, FocalPixels = 8 };
            var pose = new CameraPose { Centre = [1, 2, 3], Rotation = [0, 0, 1, 1, 0, 0, 0, 1, 0], FocalPixels = 0 };
            var camera = new PreparedBundleCamera(photo, pose);
            var evaluation = new Evaluation();
            var point = new V3(5, 4, 2);
            Check(evaluation.Project(camera, point), "Front-facing point rejected");
            Check(evaluation.U == 504 && evaluation.V == 398, "Incorrect projection");
            Check(evaluation.PointU.SequenceEqual([-1.0, 2, 0]) && evaluation.PointV.SequenceEqual([.5, 0, 2]), "Incorrect point derivatives");
            Check(evaluation.CameraU.SequenceEqual([1.0, -2, 0, -1, -10, -2]), "Incorrect horizontal pose derivative");
            Check(evaluation.CameraV.SequenceEqual([-.5, 0, -2, 8.5, 1, -4]), "Incorrect vertical pose derivative");
            pose.Centre[0] = 6;
            Check(evaluation.Project(camera, point), "Mutating the camera changed an existing snapshot");
            Check(!evaluation.Project(new PreparedBundleCamera(photo, pose), point), "Updated pose should hide the point");
        });
        tests.Run("Mixed track lengths and fixed camera columns have independent cross terms", () =>
        {
            int[][] poses = [[-1, -1, -1, -1, -1, -1], [0, 1, 2, 3, 4, 5]];
            var fixedPose = new Observation(0, []);
            var variable = new Observation(1, []);
            Track[] tracks =
            [
                new Track { Observations = [fixedPose] },
                new Track { Observations = [variable, fixedPose] },
                new Track { Observations = [variable] }
            ];
            var blocks = tracks.Select(track => new PointBlock(track, poses, [6, 6], 7, 7, new int[7])).ToArray();
            foreach (var block in blocks)
            {
                block.Reset();
            }

            blocks[0].GetCross(6, 6).X = 123;
            blocks[1].GetCross(6, 6).X = 456;
            blocks[1].GetCross(13, 6).X++;
            blocks[2].GetCross(0, 0).X = 789;
            Check(blocks[1].Cross.Length == 1 && blocks[1].Cross[0].X == 457, "Shared focal slots were not merged");
            blocks[1].Reset();
            Check(blocks[1].GetCross(0, 0).X == 0, "Reactivated term retained stale values");
            Check(blocks[0].Cross[0].X == 123 && blocks[2].Cross[0].X == 789, "Reset damaged neighbouring tracks");
        });
        tests.Run("Parallel bundle assembly preserves serial camera and point systems across batches", VerifyAssembly);
        tests.Run("Parallel Schur columns preserve full serial lower entries with missing observations", VerifySchur);
        tests.Run("Sparse parameter indices preserve long tracks, fixed poses and shared lens terms", () =>
        {
            foreach (var count in new[] { 2, 28, 29, 80 })
            {
                var cameras = Enumerable.Range(0, count).Select(i => Enumerable.Range(i * 6, 6).ToArray()).ToArray();
                Array.Fill(cameras[0], -1);
                var focal = Enumerable.Repeat(count * 6, count).ToArray();
                var track = new Track();
                for (var i = count - 1; i >= 0; i--)
                {
                    track.Observations.Add(new Observation(i, [0, 0]));
                }

                var block = new PointBlock(track, cameras, focal, count * 6 + 1, 9, new int[count * 6 + 3]);
                block.Reset();
                for (var index = 0; index < count; index++)
                {
                    var camera = count - index - 1;
                    for (var column = 0; column < 9; column++)
                    {
                        var key = column < 6 ? cameras[camera][column] : count * 6 + column - 6;
                        if (key >= 0)
                        {
                            block.GetCross(index * 9 + column, key).X++;
                        }
                    }
                }

                Check(block.Cross.Length == (count - 1) * 6 + 3, "Unexpected sparse column count");
                var expected = 6;
                foreach (var slot in block.SortedSlots)
                {
                    var term = block.Cross[slot];
                    Check(term.Key == expected++, "Sorted sparse column changed");
                    Check(term.X == (term.Key < count * 6 ? 1 : count), "Shared lens count changed");
                }
            }
        });
        tests.Run("Parallel Schur preparation preserves the degenerate geometry error", () =>
        {
            var blocks = Enumerable.Range(0, 1024).Select(_ => new PointBlock(new Track(), [], [], 0, 7, [])).ToArray();
            var eliminator = new SchurEliminator(blocks, 1, true, 4, default);
            Throws<EchoException>(() => eliminator.Reduce(blocks, 0, [0], [0]));
        });
        tests.Run("Track camera conflicts survive bit boundaries and large surveys", () =>
        {
            foreach (var cameras in new[] { 173, 512, 513, 1500 })
            {
                var first = new TrackCameraSet(cameras, 0);
                first.AddDisjoint(64);
                var second = new TrackCameraSet(cameras, cameras - 1);
                Check(!first.Overlaps(second), "Different words must not conflict");
                first.MergeDisjoint(second);
                Check(first.Overlaps(second) && first.Count == 3 && first.Contains(64), "Lost membership during merge");
            }
        });
        tests.Run("Bundle topology follows ordered camera identities and verified inputs", () =>
        {
            var cache = new BundleTrackCache();
            Photo[] photos = [new Photo { Id = "a" }, new Photo { Id = "b" }];
            List<Match>?[] matches = [new List<Match>(), null];
            cache.Store(photos, matches, []);
            Check(cache.Find(photos, matches.ToArray()) != null, "Expected topology hit");
            Check(cache.Find(photos, [new List<Match>(), null]) == null, "Reverified pair retained stale observations");
            Array.Reverse(photos);
            Check(cache.Find(photos, matches) == null, "Camera reordering retained stale indices");
        });

        tests.Run("Bundle solver uses the packaged Accelerate bridge on supported Macs", () =>
        {
            var nativeExpected = OperatingSystem.IsMacOSVersionAtLeast(13, 3)
                && File.Exists(Path.Combine(AppContext.BaseDirectory, "libEchoAccelerate.dylib"));
            Check(solver.Implementation == (nativeExpected ? "accelerate-cholesky-v1" : managed.Implementation), "Unexpected solver selection");
        });

        tests.Run("Bundle solvers agree on scaled positive-definite systems and preserve the right-hand side", () =>
        {
            foreach (var implementation in new[] { managed, solver })
            {
                foreach (var dimension in new[] { 1, 7, 64, 257 })
                {
                    foreach (var scale in new[] { 1e-12, 1.0, 1e12 })
                    {
                        VerifySystem(implementation, dimension, scale);
                    }
                }
            }
        });

        tests.Run("Bundle solvers reject indefinite, singular and non-finite systems", () =>
        {
            foreach (var implementation in new[] { managed, solver })
            {
                foreach (var matrix in new double[][] { [1, 2, 2, 1], [1, 1, 1, 1], [double.NaN, 0, 0, 1], [1, 0, 0, double.PositiveInfinity] })
                {
                    Check(!implementation.TrySolve(2, matrix, [1, 1], new double[2], default), "Invalid matrix accepted");
                }

                Check(!implementation.TrySolve(1, [1], [double.NaN], new double[1], default), "Non-finite right-hand side accepted");
                Throws<ArgumentException>(() => implementation.TrySolve(2, [1], [1, 1], new double[2], default));
                Throws<ArgumentOutOfRangeException>(() => implementation.TrySolve(0, [], [], [], default));
                var alias = new double[] { 1 };
                Throws<ArgumentException>(() => implementation.TrySolve(1, alias, [1], alias, default));
                Throws<OperationCanceledException>(() => implementation.TrySolve(1, [1], [1], new double[1], new CancellationToken(true)));
                VerifySystem(implementation, 7, 1);
            }
        });

        tests.Run("Bundle solvers can solve independent camera systems concurrently", () =>
        {
            Parallel.For(0, 16, index => VerifySystem(solver, 32 + index, 1));
        });

        tests.Run("Accelerate bundle refinement preserves reconstruction quality", CompareReconstruction);
    }

    private void VerifyAssembly()
    {
        int[][] poses = [[-1, -1, -1, -1, -1, -1], [0, -1, 1, 2, 3, 4], [5, 6, 7, 8, 9, 10]];
        int[] focal = [11, 11, 11];
        var photos = poses.Select(_ => new Photo { Width = 1000, Height = 800, FocalPixels = 700 }).ToArray();
        var cameras = poses.Select((_, i) => new CameraPose { Centre = [i, 0, 0], FocalPixels = 700 }).ToList();
        var tracks = Enumerable.Range(0, 2113).Select(i => new Track
        {
            Point = new V3(i * .001, 1, 8 + i % 3),
            Observations = [new Observation(2, [433, 514]), new Observation(0, [552, 484]), new Observation(1, [462, 511])]
        }).ToList();

        foreach (var width in new[] { 7, 9 })
        {
            var size = width + 5;
            var lens = width == 9 ? new RadialLens(.07, -.05) : default;
            PointBlock[] Blocks() => tracks.Select(track => new PointBlock(track, poses, focal, 12, width, new int[size])).ToArray();
            var left = Blocks();
            var right = Blocks();
            var full = new SchurEliminator(left, size, false, 1, default);
            var lower = new SchurEliminator(right, size, true, 4, default);
            var serial = new BundleAssembler(photos, cameras, tracks, left, poses, focal, 12, width, full, false, 1, null, default);
            var parallel = new BundleAssembler(photos, cameras, tracks, right, poses, focal, 12, width, lower, true, 4, null, default);
            foreach (var depth in new[] { 0, 9, 0 })
            {
                cameras[1].Centre[2] = depth;
                var matrix = new double[size * size];
                var actual = new double[matrix.Length];
                var rhs = new double[size];
                var result = new double[size];
                serial.Assemble(lens, matrix, rhs);
                parallel.Assemble(lens, actual, result);
                Check(rhs.Any(value => value != 0) && rhs.SequenceEqual(result), "Camera residuals changed");
                for (var i = 0; i < tracks.Count; i++)
                {
                    Check(left[i].H.SequenceEqual(right[i].H) && left[i].B.SequenceEqual(right[i].B), "Point system changed");
                    Check(left[i].Cross.ToArray().SequenceEqual(right[i].Cross.ToArray()), "Cross terms changed");
                }

                full.Reduce(left, .001, matrix, rhs);
                lower.Reduce(right, .001, actual, result);
                Check(rhs.SequenceEqual(result), "Reused scratch changed the Schur residual");
                for (var column = 0; column < size; column++)
                {
                    var start = column * size + column;
                    Check(matrix.AsSpan(start, size - column).SequenceEqual(actual.AsSpan(start, size - column)), "Camera system changed");
                }
            }
        }
    }

    private void VerifySchur()
    {
        const int dimension = 21;
        int[][] poses = [[-1, -1, -1, -1, -1, -1], [0, 1, 2, 3, 4, 5], [6, 7, 8, 9, 10, 11], [12, 13, 14, 15, 16, 17]];
        var track = new Track { Observations = [new Observation(3, []), new Observation(0, []), new Observation(1, []), new Observation(2, [])] };
        var blocks = Enumerable.Range(0, 73).Select(_ => new PointBlock(track, poses, [18, 18, 18, 18], 19, 9, new int[dimension])).ToArray();
        var parallel = new SchurEliminator(blocks, dimension, true, 6, default);
        var serial = new SchurEliminator(blocks, dimension, false, 1, default);
        foreach (var skip in new[] { -1, 0, 2, -1 })
        {
            var random = new Random(107);
            foreach (var block in blocks)
            {
                block.Reset();
                block.H[0] = 2;
                block.H[4] = 3;
                block.H[8] = 4;
                block.B[1] = .31;
                var expected = new List<int>();
                for (var i = 0; i < track.Observations.Count; i++)
                {
                    if (i == skip)
                    {
                        continue;
                    }

                    var camera = track.Observations[i].Camera;
                    int[] keys = [.. poses[camera], 18, 19, 20];
                    for (var j = 0; j < keys.Length; j++)
                    {
                        if (keys[j] < 0)
                        {
                            continue;
                        }

                        expected.Add(keys[j]);
                        ref var term = ref block.GetCross(i * 9 + j, keys[j]);
                        term.X += random.NextDouble();
                        term.Y += random.NextDouble();
                        term.Z += random.NextDouble();
                    }
                }

                Check(block.Cross.ToArray().Select(term => term.Key).SequenceEqual(expected.Distinct()), "Point update order changed");
            }

            var full = new double[dimension * dimension];
            var lower = new double[full.Length];
            var rhs = new double[dimension];
            var actual = new double[dimension];
            serial.Reduce(blocks, 0, full, rhs);
            parallel.Reduce(blocks, 0, lower, actual);
            Check(rhs.SequenceEqual(actual), "Right-hand side changed");
            for (var column = 0; column < dimension; column++)
            {
                var start = column * dimension + column;
                Check(full.AsSpan(start, dimension - column).SequenceEqual(lower.AsSpan(start, dimension - column)), "Column changed");
            }
        }
    }

    private void VerifySystem(IBundleLinearSolver implementation, int dimension, double scale)
    {
        // A dense rank-one update of a positive diagonal has a known solution,
        // with enough off-diagonal structure to exercise triangular storage.
        var matrix = new double[dimension * dimension];
        var expected = Enumerable.Range(0, dimension).Select(index => Math.Sin(index + .25)).ToArray();
        var rhs = new double[dimension];
        for (var column = 0; column < dimension; column++)
        {
            for (var row = 0; row < dimension; row++)
            {
                var value = scale * ((row == column ? 2 + row * .1 : 0) + Math.Cos(row) * Math.Cos(column));
                matrix[column * dimension + row] = value;
                rhs[row] += value * expected[column];
            }
        }

        var original = (double[])matrix.Clone();
        var originalRhs = (double[])rhs.Clone();
        var solution = new double[dimension];
        Check(implementation.TrySolve(dimension, matrix, rhs, solution, default), "Positive-definite solve failed");
        Check(rhs.SequenceEqual(originalRhs), "Right-hand side was modified");
        for (var row = 0; row < dimension; row++)
        {
            Check(Math.Abs(solution[row] - expected[row]) < 1e-10, "Incorrect solution");
            double reconstructed = 0;
            for (var column = 0; column < dimension; column++)
            {
                reconstructed += original[column * dimension + row] * solution[column];
            }

            Check(Math.Abs(reconstructed - rhs[row]) / scale < 1e-9, "Large linear-system residual");
        }
    }

    private void CompareReconstruction()
    {
        var project = new ProjectData { Settings = new Settings { BundleIterations = 20 } };
        var random = new Random(615);
        var points = Enumerable.Range(0, 80).Select(_ => new V3(random.NextDouble() * 6, random.NextDouble() * 4 - 2, 14 + random.NextDouble() * 8)).ToArray();
        var reference = new ReconstructionScene();
        var accelerated = new ReconstructionScene();
        var pixels = new double[8][][];
        for (var index = 0; index < pixels.Length; index++)
        {
            var photo = new Photo { Id = $"solver-{index}", Width = 1000, Height = 700, FocalPixels = 850 };
            project.Images.Add(photo);
            var camera = new CameraPose { ImageId = photo.Id, Centre = [index * .45, Math.Sin(index * .3) * .2, 0], FocalPixels = 850 };
            pixels[index] = points.Select(point => CameraGeometry.Project(photo, camera, point)!).ToArray();
            foreach (var scene in new[] { reference, accelerated })
            {
                scene.Cameras.Add(new CameraPose
                {
                    ImageId = camera.ImageId,
                    Centre = [camera.Centre[0], camera.Centre[1] + (index < 2 ? 0 : Math.Sin(index) * .02), 0],
                    FocalPixels = 850
                });
            }
        }

        var pairs = new List<ImagePair>();
        for (var index = 0; index < pixels.Length - 1; index++)
        {
            var pair = new ImagePair { A = project.Images[index].Id, B = project.Images[index + 1].Id };
            for (var point = 0; point < points.Length; point++)
            {
                pair.Matches.Add(new Match { A = pixels[index][point], B = pixels[index + 1][point], Manual = true });
            }

            pairs.Add(pair);
        }

        var pointsList = new CountingCloudPointList();
        accelerated.Points = pointsList;
        new BundleAdjuster(managed).Refine(project, reference, pairs, default, checkpoint: _ => { });
        new BundleAdjuster(solver).Refine(project, accelerated, pairs, default,
            checkpoint: _ => throw new InvalidOperationException("Disabled preview was constructed"), previewRequested: () => false);
        Check(pointsList.Clears == 1, "Disabled previews must only materialize the final scene");
        Check(accelerated.Bundle!.FinalMedianError < .01, "Reprojection error did not converge");
        Check(Math.Abs(reference.Bundle!.FinalMedianError - accelerated.Bundle.FinalMedianError) < 1e-6, "Reprojection quality changed");
        Check(reference.Points.Count == accelerated.Points.Count, "Reconstructed point count changed");
        for (var index = 0; index < reference.Cameras.Count; index++)
        {
            var expected = reference.Cameras[index];
            var actual = accelerated.Cameras[index];
            Check((new V3(expected.Centre) - new V3(actual.Centre)).Length < 1e-5, "Camera position changed");
            Check(Math.Abs(expected.FocalPixels - actual.FocalPixels) < 1e-4, "Focal length changed");
            for (var element = 0; element < expected.Rotation.Length; element++)
            {
                Check(Math.Abs(expected.Rotation[element] - actual.Rotation[element]) < 1e-6, "Camera rotation changed");
            }
        }
    }

    private void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}

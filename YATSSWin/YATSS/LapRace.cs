namespace YATSS
{
    public sealed record LapRaceOptions(
        int MinLapMilliseconds,
        int MaxLapMilliseconds,
        double TrackLengthFeet,
        int RawSensorLockoutMilliseconds = 0)
    {
        public static LapRaceOptions Default { get; } = new(1000, 600000, 155.0);
    }

    public enum LapUpdateKind
    {
        Started,
        Counted,
        Duplicate,
        RawIgnored,
        TooFast,
        MissedFrame,
        Invalid
    }

    public sealed record LapUpdate(
        LapUpdateKind Kind,
        int LaneIndex,
        int? LapMilliseconds,
        int MissedFrames,
        string Detail,
        bool FastestLapEligible = false,
        bool ImprovedLaneBest = false);

    public sealed record LapRaceLaneSnapshot(
        int LaneIndex,
        int TotalLapCount,
        int ManualLapAdjustment,
        int? BestLapMilliseconds,
        IReadOnlyList<LaneLapRecord> Laps);

    public sealed partial class LapRace
    {
        private sealed class LaneRuntime
        {
            public LaneRuntime(int laneIndex)
            {
                Stats = new Lane(laneIndex);
            }

            public Lane Stats { get; private set; }
            public uint? LastAcceptedTimestamp { get; set; }
            public uint? LastRawTimestamp { get; set; }
            public uint? LastSequence { get; set; }
            public int MissedFrames { get; set; }
            public int PendingMissedFrames { get; set; }
            public bool CountAfterInterruption { get; set; }
            public int RecoveryEpoch { get; set; }

            public void Reset(int laneIndex)
            {
                RecoveryEpoch++;
                Stats = new Lane(laneIndex);
                LastAcceptedTimestamp = null;
                LastRawTimestamp = null;
                LastSequence = null;
                MissedFrames = 0;
                PendingMissedFrames = 0;
                CountAfterInterruption = false;
            }
        }

        private readonly LaneRuntime[] _lanes;
        private LapRaceOptions _options;
        private readonly object _gate = new();

        public LapRace(LapRaceOptions? options = null)
        {
            _options = options ?? LapRaceOptions.Default;
            _lanes = Enumerable.Range(0, LapProtocolParser.LaneCount)
                .Select(i => new LaneRuntime(i))
                .ToArray();
        }

        public LapRaceOptions Options
        {
            get
            {
                lock (_gate)
                {
                    return _options;
                }
            }
        }

        public void SetOptions(LapRaceOptions options)
        {
            lock (_gate)
            {
                _options = options;
            }
        }

        public Lane GetLane(int laneIndex)
        {
            lock (_gate)
            {
                return _lanes[laneIndex].Stats;
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                for (int i = 0; i < _lanes.Length; i++)
                {
                    _lanes[i].Reset(i);
                }
            }
        }

        public void ResetLane(int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= _lanes.Length)
            {
                return;
            }

            lock (_gate)
            {
                _lanes[laneIndex].Reset(laneIndex);
            }
        }

        public LapUpdate Process(LapEdge edge) =>
            Process(edge, countFirstEdgeAsLap: false, fastestLapEligible: true);

        public LapUpdate Process(
            LapEdge edge,
            bool countFirstEdgeAsLap,
            bool fastestLapEligible,
            int? firstLapMilliseconds = null)
        {
            if (edge.LaneIndex < 0 || edge.LaneIndex >= _lanes.Length)
            {
                return new LapUpdate(LapUpdateKind.Invalid, edge.LaneIndex, null, 0, "lane out of range");
            }

            lock (_gate)
            {
                LaneRuntime lane = _lanes[edge.LaneIndex];

                if (lane.LastSequence.HasValue)
                {
                    uint sequenceDelta = unchecked(edge.Sequence - lane.LastSequence.Value);
                    if (sequenceDelta == 0)
                    {
                        return new LapUpdate(LapUpdateKind.Duplicate, edge.LaneIndex, null, lane.MissedFrames, "duplicate serial frame");
                    }

                    if (sequenceDelta > int.MaxValue)
                    {
                        return new LapUpdate(LapUpdateKind.Duplicate, edge.LaneIndex, null, lane.MissedFrames, "stale serial frame");
                    }

                    if (sequenceDelta > 1)
                    {
                        int missedFrames = (int)sequenceDelta - 1;
                        lane.MissedFrames += missedFrames;
                        // A rejected edge must not make the next interval look continuous.
                        lane.PendingMissedFrames += missedFrames;
                    }
                }

                lane.LastSequence = edge.Sequence;

                int rawSensorLockout = Math.Max(0, _options.RawSensorLockoutMilliseconds);
                if (rawSensorLockout > 0 && lane.LastRawTimestamp.HasValue)
                {
                    uint rawElapsed = unchecked(edge.TimestampMillis - lane.LastRawTimestamp.Value);
                    lane.LastRawTimestamp = edge.TimestampMillis;
                    if (rawElapsed < rawSensorLockout)
                    {
                        return new LapUpdate(
                            LapUpdateKind.RawIgnored,
                            edge.LaneIndex,
                            (int)Math.Min(rawElapsed, int.MaxValue),
                            lane.MissedFrames,
                            $"ignored {rawElapsed} ms raw edge below sensor lockout {rawSensorLockout} ms");
                    }
                }
                else
                {
                    lane.LastRawTimestamp = edge.TimestampMillis;
                }

                if (!lane.LastAcceptedTimestamp.HasValue)
                {
                    lane.PendingMissedFrames = 0;
                    lane.LastAcceptedTimestamp = edge.TimestampMillis;
                    if (lane.CountAfterInterruption)
                    {
                        lane.CountAfterInterruption = false;
                        lane.Stats.AddLapCountOnly(edge.TimestampMillis);
                        return new LapUpdate(LapUpdateKind.Counted, edge.LaneIndex, null,
                            lane.MissedFrames, "first crossing after controller interruption; excluded from lap timing");
                    }
                    if (countFirstEdgeAsLap)
                    {
                        if (firstLapMilliseconds.HasValue)
                        {
                            lane.Stats.AddLap(
                                firstLapMilliseconds.Value,
                                eligibleForBest: false,
                                edge.TimestampMillis);
                            return new LapUpdate(
                                LapUpdateKind.Counted,
                                edge.LaneIndex,
                                firstLapMilliseconds.Value,
                                lane.MissedFrames,
                                "first edge counted with heat-start timing; excluded from fastest lap");
                        }

                        lane.Stats.AddLapCountOnly(edge.TimestampMillis);
                        return new LapUpdate(LapUpdateKind.Counted, edge.LaneIndex, null, lane.MissedFrames, "first edge counted without lap timing");
                    }

                    return new LapUpdate(LapUpdateKind.Started, edge.LaneIndex, null, lane.MissedFrames, "first edge establishes baseline");
                }

                uint elapsed = unchecked(edge.TimestampMillis - lane.LastAcceptedTimestamp.Value);
                if (elapsed < _options.MinLapMilliseconds)
                {
                    return new LapUpdate(LapUpdateKind.TooFast, edge.LaneIndex, (int)elapsed, lane.MissedFrames, $"ignored {elapsed} ms lap below minimum {_options.MinLapMilliseconds} ms");
                }

                if (elapsed > _options.MaxLapMilliseconds || elapsed > int.MaxValue)
                {
                    lane.PendingMissedFrames = 0;
                    lane.LastAcceptedTimestamp = edge.TimestampMillis;
                    return new LapUpdate(LapUpdateKind.Invalid, edge.LaneIndex, null, lane.MissedFrames, $"ignored implausible {elapsed} ms lap and reset baseline");
                }

                int lapMilliseconds = (int)elapsed;
                lane.LastAcceptedTimestamp = edge.TimestampMillis;
                if (lane.PendingMissedFrames != 0)
                {
                    int gap = lane.PendingMissedFrames;
                    lane.PendingMissedFrames = 0;
                    lane.Stats.AddLapCountOnly(edge.TimestampMillis);
                    return new LapUpdate(LapUpdateKind.MissedFrame, edge.LaneIndex, null, lane.MissedFrames,
                        $"counted crossing after {gap} missed frame(s), excluded from lap timing");
                }
                int previousBest = lane.Stats.best_time;
                lane.Stats.AddLap(lapMilliseconds, fastestLapEligible, edge.TimestampMillis);

                return new LapUpdate(
                    LapUpdateKind.Counted,
                    edge.LaneIndex,
                    lapMilliseconds,
                    lane.MissedFrames,
                    fastestLapEligible ? "counted lap" : "counted lap; fastest lap unchanged",
                    fastestLapEligible,
                    fastestLapEligible &&
                        previousBest != int.MaxValue &&
                        lapMilliseconds < previousBest);
            }
        }

        public int[] GetLapCounts()
        {
            lock (_gate)
            {
                return _lanes.Select(lane => lane.Stats.getCount()).ToArray();
            }
        }

        public int?[] GetBestLapMilliseconds()
        {
            lock (_gate)
            {
                return _lanes
                    .Select(lane => lane.Stats.best_time == int.MaxValue ? (int?)null : lane.Stats.best_time)
                    .ToArray();
            }
        }

        public IReadOnlyList<LapRaceLaneSnapshot> GetLaneSnapshots()
        {
            lock (_gate)
            {
                return _lanes
                    .Select((lane, laneIndex) => new LapRaceLaneSnapshot(
                        laneIndex,
                        lane.Stats.getCount(),
                        lane.Stats.ManualLapAdjustment,
                        lane.Stats.best_time == int.MaxValue ? null : lane.Stats.best_time,
                        lane.Stats.GetLapRecords()))
                    .ToArray();
            }
        }

        public int AdjustLapCount(int laneIndex, int delta)
        {
            if (laneIndex < 0 || laneIndex >= _lanes.Length || delta == 0)
            {
                return 0;
            }

            lock (_gate)
            {
                return _lanes[laneIndex].Stats.AdjustLapCount(delta);
            }
        }

        public void ResetTimingForHeat(IReadOnlyList<int> lapCounts)
        {
            lock (_gate)
            {
                for (int i = 0; i < _lanes.Length; i++)
                {
                    int lapCount = i < lapCounts.Count ? Math.Max(0, lapCounts[i]) : 0;
                    _lanes[i].Stats.ResetTiming(lapCount);
                    _lanes[i].RecoveryEpoch++;
                    _lanes[i].LastAcceptedTimestamp = null;
                    _lanes[i].LastRawTimestamp = null;
                    _lanes[i].LastSequence = null;
                    _lanes[i].MissedFrames = 0;
                    _lanes[i].PendingMissedFrames = 0;
                    _lanes[i].CountAfterInterruption = false;
                }
            }
        }

        public void SeedStartLineTiming(uint timestamp)
        {
            lock (_gate)
            {
                foreach (LaneRuntime lane in _lanes)
                {
                    lane.PendingMissedFrames = 0;
                    lane.LastAcceptedTimestamp = timestamp;
                }
            }
        }

        internal void ResetCaptureBaselines()
        {
            lock (_gate)
            {
                foreach (LaneRuntime lane in _lanes)
                {
                    lane.LastAcceptedTimestamp = lane.LastRawTimestamp = lane.LastSequence = null;
                    lane.PendingMissedFrames = 0;
                    lane.CountAfterInterruption = false;
                }
            }
        }

        public void InterruptTiming()
        {
            lock (_gate)
            {
                foreach (LaneRuntime lane in _lanes)
                {
                    lane.CountAfterInterruption |= lane.LastAcceptedTimestamp.HasValue;
                    lane.PendingMissedFrames = 0;
                    lane.LastAcceptedTimestamp = null;
                    lane.LastRawTimestamp = null;
                    lane.LastSequence = null;
                }
            }
        }

        public double CalculateMilesPerHour(int lapMilliseconds)
        {
            if (lapMilliseconds <= 0)
            {
                return 0.0;
            }

            double seconds = lapMilliseconds / 1000.0;
            return (_options.TrackLengthFeet / seconds) / 1.467;
        }
    }
}

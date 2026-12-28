using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace UniLyricSync.Tests
{
    public sealed class UniLyricEvaluatorTests
    {
        private static readonly Color32 DefaultCol = new Color32(140, 140, 140, 255);
        private static readonly Color32 HighlightCol = new Color32(255, 255, 255, 255);
        private static readonly Color32 DoneCol = new Color32(90, 90, 90, 255);

        [Test]
        public void EvaluateWordColor_InstantTransition_SwitchesAtBoundaries()
        {
            var marker = new UniLyricMarker(1.0f, 2.0f, 0, 5);

            Assert.AreEqual(DefaultCol, UniLyricEvaluator.EvaluateWordColor(in marker, 0.5f, DefaultCol, HighlightCol, DoneCol, 0f));
            Assert.AreEqual(HighlightCol, UniLyricEvaluator.EvaluateWordColor(in marker, 1.0f, DefaultCol, HighlightCol, DoneCol, 0f));
            Assert.AreEqual(HighlightCol, UniLyricEvaluator.EvaluateWordColor(in marker, 2.0f, DefaultCol, HighlightCol, DoneCol, 0f));
            Assert.AreEqual(DoneCol, UniLyricEvaluator.EvaluateWordColor(in marker, 2.01f, DefaultCol, HighlightCol, DoneCol, 0f));
        }

        [Test]
        public void EvaluateWordColor_SmoothTransition_InterpolatesOnEntryAndExit()
        {
            var marker = new UniLyricMarker(1.0f, 2.0f, 0, 5);

            Color32 midIn = UniLyricEvaluator.EvaluateWordColor(in marker, 1.1f, DefaultCol, HighlightCol, DoneCol, 0.2f);
            Assert.Greater(midIn.r, DefaultCol.r);
            Assert.Less(midIn.r, HighlightCol.r);

            Color32 fullActive = UniLyricEvaluator.EvaluateWordColor(in marker, 1.5f, DefaultCol, HighlightCol, DoneCol, 0.2f);
            Assert.AreEqual(HighlightCol, fullActive);

            Color32 midOut = UniLyricEvaluator.EvaluateWordColor(in marker, 2.1f, DefaultCol, HighlightCol, DoneCol, 0.2f);
            Assert.Greater(midOut.r, DoneCol.r);
            Assert.Less(midOut.r, HighlightCol.r);

            Color32 fullDone = UniLyricEvaluator.EvaluateWordColor(in marker, 2.25f, DefaultCol, HighlightCol, DoneCol, 0.2f);
            Assert.AreEqual(DoneCol, fullDone);
        }

        [Test]
        public void Runtime_ToleratesEmptyDataAndOlderSchemaVersion()
        {
            UniLyricData data = UniLyricData.CreateRuntimeInstance(
                clip: null,
                lyrics: string.Empty,
                wordMarkers: null,
                defaultCol: DefaultCol,
                highlightCol: HighlightCol,
                doneCol: DoneCol,
                transitionSeconds: 0.08f,
                version: 1);

            try
            {
                Assert.AreEqual(UniLyricData.CurrentSchemaVersion, data.SchemaVersion);

                var buffer = new Color32[0];
                UniLyricEvaluator.EvaluateAllWordColors(data, 1.0f, buffer, out int activeIndex);
                Assert.AreEqual(-1, activeIndex);

                var issues = new List<UniLyricValidationIssue>();
                Assert.AreEqual(0, data.Validate(issues));
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void Validate_DetectsOverlapsAndOutOfRangeCharSpans()
        {
            var markers = new[]
            {
                new UniLyricMarker(0.0f, 1.0f, 0, 5),
                new UniLyricMarker(0.5f, 1.5f, 4, 10)
            };

            UniLyricData data = UniLyricData.CreateRuntimeInstance(
                clip: null,
                lyrics: "Hello world",
                wordMarkers: markers,
                defaultCol: DefaultCol,
                highlightCol: HighlightCol,
                doneCol: DoneCol);

            try
            {
                var issues = new List<UniLyricValidationIssue>();
                int count = data.Validate(issues);
                Assert.GreaterOrEqual(count, 3);
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void UniLyricPlayer_FiresOnWordHighlighted_WithoutEditorOrAudioHardware()
        {
            var markers = new[]
            {
                new UniLyricMarker(0.0f, 0.5f, 0, 5),
                new UniLyricMarker(0.6f, 1.2f, 6, 5)
            };

            UniLyricData data = UniLyricData.CreateRuntimeInstance(
                clip: null,
                lyrics: "Hello world",
                wordMarkers: markers,
                defaultCol: DefaultCol,
                highlightCol: HighlightCol,
                doneCol: DoneCol,
                transitionSeconds: 0.05f);

            var go = new GameObject("UniLyricPlayerTest");
            try
            {
                var player = go.AddComponent<UniLyricPlayer>();
                var highlighted = new List<int>();
                player.OnWordHighlighted += (idx, _) => highlighted.Add(idx);

                player.SetData(data);
                player.EvaluateAtTime(0.25f);
                player.EvaluateAtTime(0.55f); // silent gap between words
                player.EvaluateAtTime(0.80f);

                CollectionAssert.AreEqual(new[] { 0, 1 }, highlighted);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(data);
            }
        }
    }
}

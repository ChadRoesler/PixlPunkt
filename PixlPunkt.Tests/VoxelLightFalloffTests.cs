namespace PixlPunkt.Tests;

using System.Numerics;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Voxel;

/// <summary>
/// The voxel light fades between two radii you can draw a ring at: full strength out to the
/// start, nothing past the end, a straight fade between.
/// </summary>
/// <remarks>
/// 27 Dec 2026. It used to be <c>1 / (1 + k * distance)</c>, which has no start and no stop, so
/// there was nothing to show Chad where the falloff "starts and stops".
/// </remarks>
[TestFixture]
public sealed class VoxelLightFalloffTests
{
    [Test]
    public void FullInsideTheStart_NothingPastTheEnd_AndHalfWayIsHalf()
    {
        VoxelLightFalloff.Attenuation(0f, start: 4f, end: 12f, legacyFalloff: 9f).Should().Be(1f);
        VoxelLightFalloff.Attenuation(4f, 4f, 12f, 9f).Should().Be(1f);
        VoxelLightFalloff.Attenuation(8f, 4f, 12f, 9f).Should().BeApproximately(0.5f, 1e-6f, "half way between the rings is half the light");
        VoxelLightFalloff.Attenuation(12f, 4f, 12f, 9f).Should().Be(0f);
        VoxelLightFalloff.Attenuation(500f, 4f, 12f, 9f).Should().Be(0f);
    }

    [Test]
    public void AStartAtOrPastTheEnd_IsAHardEdge()
    {
        VoxelLightFalloff.Attenuation(5.9f, start: 6f, end: 6f, legacyFalloff: 0f).Should().Be(1f);
        VoxelLightFalloff.Attenuation(6.1f, 6f, 6f, 0f).Should().Be(0f);
    }

    [Test]
    public void ALightWithNoRadii_StillFadesTheOldWay()
    {
        // end == 0: saved before radii existed, and not converted yet
        VoxelLightFalloff.Attenuation(10f, start: 0f, end: 0f, legacyFalloff: 0.1f).Should().BeApproximately(0.5f, 1e-6f);
        VoxelLightFalloff.Attenuation(10f, 0f, 0f, 0f).Should().Be(1f);
        VoxelLightFalloff.HasRadii(0f).Should().BeFalse();
        VoxelLightFalloff.HasRadii(3f).Should().BeTrue();
        new VoxelWorkspaceDocumentState().LightFalloffEnd.Should().Be(0f, "a state nobody has touched has no radii, so old files and old code paths render as they did");
    }

    [TestCase(0.05f, 20f, 60f)]      // the old out-of-the-box light
    [TestCase(0.0234f, 44f, 100f)]   // the old per-model preset on a 32 cube
    [TestCase(0.5f, 3f, 14f)]        // a tight, steep light
    [TestCase(0.02f, 0f, 30f)]       // a light sitting inside the model
    public void RadiiWorkedOutFromAnOldFalloff_LightTheModelAsItDid(float oldFalloff, float nearest, float farthest)
    {
        var radii = VoxelLightFalloff.FromLegacy(oldFalloff, nearest, farthest);

        radii.End.Should().BeGreaterThan(radii.Start);
        radii.Start.Should().BeGreaterThanOrEqualTo(0f);
        radii.IntensityScale.Should().BeInRange(0.01f, 1f);

        // Across the model itself, old and new are close: exact at both ends, and never far off between.
        for (int i = 0; i <= 20; i++)
        {
            float d = nearest + (farthest - nearest) * (i / 20f);
            float before = 1f / (1f + oldFalloff * d);
            float after = radii.IntensityScale * VoxelLightFalloff.Attenuation(d, radii.Start, radii.End, oldFalloff);
            after.Should().BeApproximately(before, 0.08f, $"at distance {d} from the light");
        }

        float atNearest = radii.IntensityScale * VoxelLightFalloff.Attenuation(nearest, radii.Start, radii.End, oldFalloff);
        atNearest.Should().BeApproximately(1f / (1f + oldFalloff * nearest), 0.002f, "the fit is laid through the near end of the model");
        float atFarthest = radii.IntensityScale * VoxelLightFalloff.Attenuation(farthest, radii.Start, radii.End, oldFalloff);
        atFarthest.Should().BeApproximately(1f / (1f + oldFalloff * farthest), 0.002f, "and through the far end");
    }

    [Test]
    public void AnOldLightWithNoFalloffAtAll_KeepsTheWholeModelAtFullStrength()
    {
        var radii = VoxelLightFalloff.FromLegacy(0f, nearest: 10f, farthest: 40f);

        radii.Start.Should().BeGreaterThan(40f);
        radii.IntensityScale.Should().Be(1f);
    }

    [Test]
    public void ALightNobodyHasSetUp_GetsRingsThatFrameTheModel()
    {
        var radii = VoxelLightFalloff.Recommended(lightToCentre: 70f, modelRadius: 28f);

        radii.Start.Should().BeInRange(70f - 28f, 70f, "the near side of the model is inside full strength");
        radii.End.Should().BeGreaterThan(70f + 28f, "the far side still gets some");
        radii.End.Should().BeLessThan(70f + 28f * 3f, "and the outer ring is not off in the next county");
    }

    // ── through the renderer ────────────────────────────────────────────────

    private const int Size = 4;
    private const int View = 96;

    private static byte[] RenderLit(float start, float end, float intensity = 1f)
    {
        var volume = new VoxelVolume(Size);
        for (int x = 0; x < Size; x++)
            for (int y = 0; y < Size; y++)
                for (int z = 0; z < Size; z++)
                    volume.SetVoxel(x, y, z, Rgba32.Opaque(200, 200, 200));

        var camera = new OrbitCamera(Size);
        camera.ConfigureForVolume(Size);
        camera.ResizeViewport(View, View);
        var buffer = new byte[View * View * 4];
        VoxelRenderer.Render(volume, camera, View, View, buffer, options: new VoxelRenderer.RenderOptions
        {
            LightingEnabled = true,
            LightPosition = new Vector3(-10f, 10f, -10f),      // up and to the camera's side of the model
            LightIntensity = intensity,
            LightFalloffStart = start,
            LightFalloffEnd = end,
        });
        return buffer;
    }

    private static long Brightness(byte[] bgra)
    {
        long sum = 0;
        for (int i = 0; i < bgra.Length; i += 4) sum += bgra[i] + bgra[i + 1] + bgra[i + 2];
        return sum;
    }

    [Test]
    public void AModelPastTheEndRing_GetsNoLightFromIt()
    {
        byte[] outOfReach = RenderLit(start: 0f, end: 1f);            // the model is about 17 voxels from the light
        byte[] lightSwitchedOff = RenderLit(start: 50f, end: 100f, intensity: 0f);

        outOfReach.Should().Equal(lightSwitchedOff, "past the end ring the light adds nothing: ambient and shadow tint only");
    }

    [Test]
    public void AModelInsideTheStartRing_IsBrighterThanOneInTheFade_WhichIsBrighterThanOnePastTheEnd()
    {
        long inside = Brightness(RenderLit(start: 50f, end: 100f));
        long inTheFade = Brightness(RenderLit(start: 0f, end: 30f));
        long past = Brightness(RenderLit(start: 0f, end: 1f));

        inside.Should().BeGreaterThan(inTheFade);
        inTheFade.Should().BeGreaterThan(past);
    }
}

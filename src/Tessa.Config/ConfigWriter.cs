using System.Text.Json.Nodes;

namespace Tessa.Config;

// Writes a resolved config back in the config-file format (same keys as ConfigLoader
// reads, absolute paths). Used for the run manifest, so a run can be repeated by loading
// the manifest's "config" section as a config file.
public static class ConfigWriter
{
    public static JsonObject ToJson(AppConfig config)
    {
        var json = new JsonObject
        {
            ["macroscopic_strain"] = config.MacroscopicStrain,
            ["orientation_sample_path"] = config.OrientationSamplePath,
            ["tessellation_path"] = config.TessellationPath,
            ["inner_cells_path"] = config.InnerCellsPath,
            ["target_path"] = config.TargetPath,
            ["param_path"] = config.ParamPath,
            ["neighbor_matrix_path"] = config.NeighborMatrixPath,
            ["max_lamellae_per_cell"] = config.MaxLamellaePerCell,
            ["min_distance_from_endpoints"] = config.MinDistanceFromEndpoints,
            ["min_distance_among_lamellae"] = config.MinDistanceAmongLamellae,
            ["min_lamella_width"] = config.MinLamellaWidth,
            ["max_lamella_width"] = config.MaxLamellaWidth,
            ["growth_rates"] = Numbers(config.GrowthRates),
            ["critical_propensity_smallest_cell"] = config.CriticalPropensitySmallestCell,
            ["critical_propensity_largest_cell"] = config.CriticalPropensityLargestCell,
            ["kappa"] = config.Kappa,
            ["us"] = Numbers(config.Us),
            ["vs"] = Numbers(config.Vs),
            ["use_moving_average"] = config.UseMovingAverage,
            ["solver_backend"] = ConfigLoader.SolverBackendToString(config.SolverBackend),
            ["strain"] = config.Strain,
            ["seed"] = config.Seed,
            ["run_workdir_policy"] = ConfigLoader.RunWorkdirPolicyToString(config.RunWorkdirPolicy),
            ["model"] = ModelToJson(config.Model),
        };
        if (config.RunId is not null)
            json["run_id"] = config.RunId;
        return json;
    }

    public static JsonObject ModelToJson(ModelOptions model) => new()
    {
        ["exact_cell_volume"] = model.ExactCellVolume,
        ["full_precision_geometry"] = model.FullPrecisionGeometry,
        ["canonical_normal_sign"] = model.CanonicalNormalSign,
        ["twin_variant_order"] = ConfigLoader.TwinVariantOrderToString(model.TwinVariantOrder),
        ["placement_rules"] = ConfigLoader.PlacementRulesToString(model.PlacementRules),
        ["threshold_cells"] = ConfigLoader.ThresholdCellsToString(model.ThresholdCells),
        ["random_streams"] = ConfigLoader.RandomStreamsToString(model.RandomStreams),
        ["consistent_neper_export"] = model.ConsistentNeperExport,
        ["neper_regularization"] = model.NeperRegularization,
        ["mismatch_search_sweeps"] = model.MismatchSearchSweeps,
        ["mismatch_fluctuation_scale"] = model.MismatchFluctuationScale,
        ["mismatch_cube_faces"] = ConfigLoader.MismatchCubeFacesToString(model.MismatchCubeFaces),
        ["neighbour_coupling"] = ConfigLoader.NeighbourCouplingToString(model.NeighbourCoupling),
        ["neighbour_coupling_strength"] = model.NeighbourCouplingStrength,
        ["neighbour_coupling_sweeps"] = model.NeighbourCouplingSweeps,
        ["lamella_width_exponent"] = model.LamellaWidthExponent,
        ["lamellae"] = LamellaOptionsJson.ToJson(model.Lamellae),
    };

    private static JsonArray Numbers(IEnumerable<double> values) =>
        new(values.Select(v => (JsonNode)v).ToArray());
}

function run_mustelem_fatlab(input_dir, fatlab_dir)
% Headless Mustelem driver for FATLAB's own fatigue engine (fatigue_calc.m and the
% functions it calls). Runs unchanged in GNU Octave and MATLAB.
%
% mustelem_fatigue_cuda_runner.py --engine fatlab writes input_dir:
%   params.json             FATLAB options, SN curve, load-stress relationships, case list
%   normals.bin, axes.bin   [n_nodes x 3] surface node frames (critical plane)
%   run_nodes.bin           1-based node indices to analyse
%   case_<k>_loads.bin      [n_steps x n_loads] scaled load-time series of case k
%   case_<k>_stress.bin     [n_nodes x n_ulc x 6] unit-load stresses (raw, not divided by L)
% All .bin files are little-endian float64 in column-major order. The driver writes
%   results.bin             [n_nodes x 10] Dtot UR Nlife dSeq dSeq1 dSeq2 Nload Smin Smax cp
%   plane_damage.bin        [n_nodes x n_planes] Dcp
% Independent load cases use FATLAB's "continue analysis" accumulation (options.accumulation = 2),
% which adds damage on each physical plane before the governing plane is chosen.

    here = fileparts(mfilename('fullpath'));
    if exist(fatlab_dir, 'file') == 2
        fatlab_dir = fileparts(fatlab_dir);
    end
    required = {'fatigue_calc.m', 'node_calc.m', 'calc_stress.m', 'calc_stress_nonlinear.m', ...
                'calc_fatigue_stress.m', 'cycle_counter.m', 'damage_calc.m', 'mean_stress.m', ...
                'equivalent_stress_bilin.m', 'getSNcurveForNode.m'};
    for i = 1:numel(required)
        if ~exist(fullfile(fatlab_dir, required{i}), 'file')
            error('mustelem:fatlab', 'FATLAB folder %s does not contain %s.', fatlab_dir, required{i});
        end
    end
    addpath(fatlab_dir);
    addpath(fullfile(here, 'compat'), '-end');  % stand-ins for Windows-only mex builds
    addpath(fullfile(here, 'headless'));        % before FATLAB: replaces GUI progress bars

    p = jsondecode(fileread(fullfile(input_dir, 'params.json')));
    n_nodes = p.nNodes;
    model.surf.node_normals = read_bin(fullfile(input_dir, 'normals.bin'), [n_nodes 3]);
    model.surf.node_axis    = read_bin(fullfile(input_dir, 'axes.bin'), [n_nodes 3]);
    part_ids_file = fullfile(input_dir, 'part_ids.bin');
    if exist(part_ids_file, 'file')
        part_ids = round(read_bin(part_ids_file, [n_nodes 1]));
    else
        part_ids = ones(n_nodes, 1);
    end
    model.surf.mapping.ni2part_id = part_ids;
    model.surf.mapping.ni2noparts = ones(n_nodes, 1);
    run_nodes = read_bin(fullfile(input_dir, 'run_nodes.bin'), [p.nRunNodes 1]);

    if isfield(p, 'snCurves') && ~isempty(p.snCurves)
        raw_sn = p.snCurves;
        if iscell(raw_sn)
            SN = [raw_sn{:}];
        else
            SN = raw_sn;
        end
    else
        SN = p.sn;
    end
    for k = 1:numel(SN)
        model.parts(k).SNcurve = k;
    end
    options.stress_mode  = p.stressMode;
    options.cycle_count  = p.cycleCount;
    options.racetrack    = p.racetrack;
    options.multiaxial   = p.multiaxial;
    options.multi.criterion    = p.multi.criterion;
    options.multi.n_planes     = reshape(p.multi.nPlanes, 1, []);
    options.multi.k            = reshape(p.multi.k, 1, []);
    options.multi.shear_cycles = p.multi.shearCycles;
    options.n_nodes_all  = n_nodes;
    options.n_cores      = 1;
    options.toolbox_parallel_computing = 0;

    cases = p.cases;
    if isstruct(cases), cases = num2cell(cases); end
    results = [];
    for c = 1:numel(cases)
        cs = cases{c};
        fprintf('FATLAB load case %d/%d: %s\n', c, numel(cases), cs.name);
        mustelem_fatlab_progress('case', c, numel(cases));
        loads = cs.loads;
        if isstruct(loads), loads = num2cell(loads); end
        n_loads = numel(loads);
        n_ulc = sum(cellfun(@(item) numel(item.ulcLoadValues), loads));

        % FATLAB load-stress relationship tables (setup_model_nonlinear.m):
        %   load_table = [load_type fromULC toULC n_ULCs], ULC_table = [load_no load_val var_val]
        load_table = zeros(n_loads, 4, 'int8');
        ULC_table  = zeros(n_ulc, 3, 'single');
        u = 0;
        for i = 1:n_loads
            values = loads{i}.ulcLoadValues;
            if isfield(loads{i}, 'ulcVarValues') && ~isempty(loads{i}.ulcVarValues)
                var_values = loads{i}.ulcVarValues;
            else
                var_values = zeros(size(values));
            end
            var_load_idx = 0;
            if isfield(loads{i}, 'varLoadIndex') && ~isempty(loads{i}.varLoadIndex)
                var_load_idx = loads{i}.varLoadIndex;
            end
            load_table(i, :) = [loads{i}.loadType, u + 1, u + numel(values), numel(values)];
            for j = 1:numel(values)
                u = u + 1;
                ULC_table(u, :) = [i, values(j), var_values(j)];
                FE(1).ULC(u).load_val = values(j); %#ok<AGROW> no 'type' field: stock FATLAB tables
                FE(1).ULC(u).var_val  = var_values(j);
                if var_load_idx > 0
                    FE(1).ULC(u).var_load_index = var_load_idx;
                end
            end
        end
        stress = single(read_bin(fullfile(input_dir, cs.stressFile), [n_nodes n_ulc 6]));
        node_stress(n_nodes).table = [];
        for ni = 1:n_nodes
            node_stress(ni).table = reshape(stress(ni, :, :), n_ulc, 6);
        end
        FE(1).load_table  = load_table;
        FE(1).ULC_table   = ULC_table;
        FE(1).node_stress = node_stress;
        n_load_cols = n_loads;
        if isfield(cs, 'nLoadCols') && ~isempty(cs.nLoadCols) && cs.nLoadCols > 0
            n_load_cols = cs.nLoadCols;
        end
        LC(1).L = read_bin(fullfile(input_dir, cs.loadsFile), [cs.nSteps n_load_cols]);
        LC(1).n = cs.repetitions;

        options.accumulation = 1 + (c > 1);
        results = fatigue_calc(FE, LC, SN, options, model, results, run_nodes);
        clear FE LC node_stress stress
    end

    out = [results.Dtot, results.UR, results.Nlife, results.dSeq, results.dSeq1, results.dSeq2, ...
           results.Nload, results.Smin(:, end), results.Smax(:, end), results.cp];
    write_bin(fullfile(input_dir, 'results.bin'), out);
    write_bin(fullfile(input_dir, 'plane_damage.bin'), results.Dcp);
    mustelem_fatlab_progress('done');
end

function value = read_bin(file_name, dims)
    fid = fopen(file_name, 'r', 'ieee-le');
    if fid < 0, error('mustelem:fatlab', 'Cannot open %s.', file_name); end
    data = fread(fid, Inf, 'double');
    fclose(fid);
    if numel(data) ~= prod(dims)
        error('mustelem:fatlab', '%s holds %d values; expected %d.', file_name, numel(data), prod(dims));
    end
    value = reshape(data, dims);
end

function write_bin(file_name, value)
    fid = fopen(file_name, 'w', 'ieee-le');
    if fid < 0, error('mustelem:fatlab', 'Cannot write %s.', file_name); end
    fwrite(fid, double(value), 'double');
    fclose(fid);
end

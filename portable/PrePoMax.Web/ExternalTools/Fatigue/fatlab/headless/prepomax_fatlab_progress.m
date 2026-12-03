function prepomax_fatlab_progress(kind, a, b)
% Machine-readable progress for prepomax_fatigue_cuda_runner.py: FATLAB_PROGRESS:<0..1>
    persistent case_index case_count
    if isempty(case_index), case_index = 1; case_count = 1; end
    switch kind
        case 'case'
            case_index = a; case_count = b; fraction = 0;
        case 'node'
            fraction = a;
        otherwise
            case_index = case_count; fraction = 1;
    end
    fprintf('FATLAB_PROGRESS:%.4f\n', ((case_index - 1) + min(max(fraction, 0), 1)) / case_count);
    if exist('fflush', 'builtin') || exist('fflush', 'file'), fflush(stdout); end
end

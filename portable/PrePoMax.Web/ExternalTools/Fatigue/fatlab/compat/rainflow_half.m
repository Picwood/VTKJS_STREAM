function rf = rainflow_half(~) %#ok<STOUT>
% FATLAB ships Rainflow half only as rainflow_half.mexw64 (no source), so it runs only in
% MATLAB on Windows, where that binary takes precedence over this file.
    error('prepomax:fatlab', ['FATLAB''s Rainflow half counter exists only as a Windows MEX binary. ' ...
          'Select Reservoir, Rainflow or Single cycle, or run FATLAB in MATLAB on Windows.']);
end

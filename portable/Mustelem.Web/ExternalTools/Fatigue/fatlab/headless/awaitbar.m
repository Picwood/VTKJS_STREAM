function out = awaitbar(fraction, varargin)
% Headless replacement for FATLAB's GUI waitbar: reports progress and never aborts.
% Mustelem cancels a run by terminating the process tree.
    mustelem_fatlab_progress('node', fraction);
    out = false;
    if nargin > 1, out = []; end  % awaitbar(0, message) returns a handle; delete([]) is a no-op
end

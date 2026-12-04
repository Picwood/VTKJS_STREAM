function h = waitbar(fraction, varargin)
% Headless replacement for GUI waitbar so GNU Octave never initializes a plot window.
    mustelem_fatlab_progress('node', fraction);
    h = [];
end

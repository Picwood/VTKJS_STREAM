function h = waitbar(fraction, varargin)
% Headless replacement for GUI waitbar so GNU Octave never initializes a plot window.
    prepomax_fatlab_progress('node', fraction);
    h = [];
end

function varargout = race_track_filter_mex(peaks, threshold)
% Stand-in for the Windows-only race_track_filter_mex.mexw64: FATLAB's own race_track_filter.m source.
    [varargout{1:max(nargout,1)}] = race_track_filter(peaks, threshold);
end

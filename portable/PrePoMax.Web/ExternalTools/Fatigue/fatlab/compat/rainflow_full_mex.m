function varargout = rainflow_full_mex(S)
% Stand-in for the Windows-only rainflow_full_mex.mexw64: FATLAB's own rainflow_full.m source.
    [varargout{1:max(nargout,1)}] = rainflow_full(S);
end

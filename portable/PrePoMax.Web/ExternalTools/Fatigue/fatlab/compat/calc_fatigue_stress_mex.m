function varargout = calc_fatigue_stress_mex(S, stress_mode, multi)
% Stand-in for the Windows-only calc_fatigue_stress_mex.mexw64: FATLAB's own calc_fatigue_stress.m source.
    [varargout{1:max(nargout,1)}] = calc_fatigue_stress(S, stress_mode, multi);
end

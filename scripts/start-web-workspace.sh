#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/linux-viewer-common.sh"
if [[ "${1:-}" == --help ]]; then
    echo 'Usage: bash scripts/start-web-workspace.sh [--build]'
    echo 'Starts the private browser pre/post pilot at http://localhost:5180.'
    echo 'Set MUSTELEM_WEB_PORT to use a different port.'
    exit 0
fi
[[ $# == 0 || ( $# == 1 && $1 == --build ) ]] || linux_viewer_fail 'Unexpected argument. Use --help.'
linux_viewer_dotnet
web_client="$linux_viewer_root/prototypes/VtkJsStreaming/src/client"
web_server="$linux_viewer_root/prototypes/VtkJsStreaming/src/Mustelem.Render.Server"
if [[ "${1:-}" == --build ]]; then
    (cd "$linux_viewer_root/portable" && "$linux_dotnet" build Mustelem.Web/Mustelem.Web.csproj -c Release --nologo)
    (cd "$linux_viewer_root/portable" && "$linux_dotnet" build "$web_server/Mustelem.Render.Server.csproj" -c Release --nologo)
    if [[ ! -d "$web_client/node_modules" ]]; then (cd "$web_client" && npm ci); fi
    (cd "$web_client" && npm run build)
fi
export MUSTELEM_WEB_RENDER_SERVER="$web_server/bin/Release/net8.0/Mustelem.Render.Server.dll"
export MUSTELEM_WEB_CLIENT_ROOT="$web_client/dist"
export MUSTELEM_WEB_DOTNET="$linux_dotnet"
default_ccx_optim="$linux_viewer_root/CalculiX/ccx_2.23_Optim/ccx_2.21_MT_pardiso_pastix_optim"
if [[ -z "${MUSTELEM_WEB_CCX_OPTIM:-${PREPOMAX_WEB_CCX_OPTIM:-}}" && -x "$default_ccx_optim" ]]; then
    export MUSTELEM_WEB_CCX_OPTIM="$default_ccx_optim"
fi
# The existing renderer targets .NET 8; the portable Linux runtime is .NET 10.
export DOTNET_ROLL_FORWARD=Major
export DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false
web_assembly="$linux_viewer_root/portable/Mustelem.Web/bin/Release/net10.0/Mustelem.Web.dll"
[[ -f "$web_assembly" && -f "$MUSTELEM_WEB_RENDER_SERVER" && -f "$MUSTELEM_WEB_CLIENT_ROOT/workspace.html" ]] || linux_viewer_fail 'Build first: bash scripts/start-web-workspace.sh --build'
echo "Mustelem browser workspace: http://localhost:${MUSTELEM_WEB_PORT:-${PREPOMAX_WEB_PORT:-5180}}"
if [[ -n "${MUSTELEM_WEB_CCX_OPTIM:-${PREPOMAX_WEB_CCX_OPTIM:-}}" ]]; then
    echo "CalculiX morph-optimization solver: $MUSTELEM_WEB_CCX_OPTIM"
fi
exec "$linux_dotnet" "$web_assembly"

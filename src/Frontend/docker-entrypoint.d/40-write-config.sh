#!/bin/sh
set -eu

graphql_url="${VITE_GRAPHQL_URL:-http://localhost:5001/graphql}"
signalr_url="${VITE_SIGNALR_URL:-http://localhost:5002/hubs/readings}"

escape() {
  printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g'
}

cat > /usr/share/nginx/html/config.js <<EOF
window.__APP_CONFIG__ = {
  graphqlUrl: "$(escape "$graphql_url")",
  signalrUrl: "$(escape "$signalr_url")"
};
EOF

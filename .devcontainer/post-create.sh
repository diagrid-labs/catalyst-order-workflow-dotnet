set -euo pipefail

# Install the Dapr CLI 1.19.1.
wget -q https://raw.githubusercontent.com/dapr/cli/master/install/install.sh -O - | /bin/bash -s 1.19.1

# Install exactly the Aspire CLI the demo is built for (Aspire 13 CLIs can't run this AppHost).
curl -fsSL https://aka.ms/aspire/get/install.sh | bash -s -- --version 17.0.0
echo 'export PATH="$HOME/.aspire/bin:$PATH"' >> ~/.bashrc
export PATH="$HOME/.aspire/bin:$PATH"

# Local Dapr mode needs the Dapr runtime, placement and scheduler containers.
dapr uninstall --all || true
dapr init --runtime-version 1.19.2

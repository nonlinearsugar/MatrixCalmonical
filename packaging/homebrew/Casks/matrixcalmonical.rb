cask "matrixcalmonical" do
  arch arm: "arm64", intel: "x64"

  version "1.7.0"
  sha256 arm:   "b804b006ecc08db7e6ad6fc49ccd9bda45c540c68f344120da25fcce5b6570f9",
         intel: "7b68b92923b45804cab7ec9ed94fffcbb1d726aab83dc885dc3840a5273fb168"

  url "https://github.com/nonlinearsugar/MatrixCalmonical/releases/download/v#{version}/MatrixCalmonical-macos-#{arch}.tar.gz",
      verified: "github.com/nonlinearsugar/MatrixCalmonical/"
  name "MatrixCalmonical"
  desc "Standalone 120Hz+ GPU Matrix & Animatrix screensaver with OLED burn-in protection"
  homepage "https://nonlinearsugar.github.io/MatrixCalmonical/"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on macos: ">= :ventura"

  app "MatrixCalmonical.app"
  binary "#{appdir}/MatrixCalmonical.app/Contents/MacOS/matrixcalmonical"

  uninstall launchctl: "io.github.nonlinearsugar.matrixcalmonical.idle"

  zap trash: [
    "~/.config/MatrixCalmonical",
    "~/Library/Application Support/MatrixCalmonical",
    "~/Library/Caches/MatrixCalmonical",
    "~/Library/LaunchAgents/io.github.nonlinearsugar.matrixcalmonical.idle.plist",
  ]

  caveats <<~EOS
    MatrixCalmonical runs 100% locally with zero background daemon by default:
      • Open Settings Studio & 7-Step Wizard:  matrixcalmonical --config
      • Launch Fullscreen Across All Displays: matrixcalmonical --screensaver
      • Optional Idle Auto-Start (e.g. 10m):   matrixcalmonical --install-idle 10
      • Remove Optional Idle LaunchAgent:      matrixcalmonical --uninstall-idle

    Because open-source releases are ad-hoc signed without an Apple Developer ID
    certificate, install with `--no-quarantine` or clear Gatekeeper quarantine once:
      xattr -cr "#{appdir}/MatrixCalmonical.app"
  EOS
end

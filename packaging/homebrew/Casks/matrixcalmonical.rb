cask "matrixcalmonical" do
  arch arm: "arm64", intel: "x64"

  version "1.8.2"
  sha256 arm:   "d36e998aa321112e525805c76f9abdbcc18fb51d29338c13f75c6a9f46aa1f14",
         intel: "577705acf2a1bd9431b536cee3fa5814c1d512943b315191f90127e4ca9b73f3"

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

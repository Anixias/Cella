const fs = require("fs");
const path = require("path");

const repository = path.join(__dirname, "..", "..");
const version = fs.readFileSync(path.join(repository, "version.txt"), "utf8").trim();
const manifestPath = path.join(__dirname, "package.json");
const manifest = fs.readFileSync(manifestPath, "utf8");
const updated = manifest.replace(/("version":\s*")[^"]*"/, `$1${version}"`);
if (updated !== manifest)
	fs.writeFileSync(manifestPath, updated);

fs.copyFileSync(path.join(repository, "LICENSE"), path.join(__dirname, "LICENSE"));

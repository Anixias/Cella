const fs = require("fs");
const path = require("path");

const repository = path.join(__dirname, "..", "..");
fs.copyFileSync(path.join(repository, "LICENSE"), path.join(__dirname, "LICENSE"));
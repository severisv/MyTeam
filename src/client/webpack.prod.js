const path = require("path");
const TerserPlugin = require("terser-webpack-plugin");

console.log("Bundling for production...");


module.exports = {
  mode: "production",
  entry: [ "./src/App.fs.js"],
  output: {
    filename: "[name].js",
    path: path.join(__dirname, "../server/wwwroot/compiled/client")
  },
  module: {
  
  },
  optimization: {
    // JavaScript is minified with terser on purpose. webpack 5.114's built-in minifier (its default)
    // miscompiled this app: List.item returned the first element (webpack issues 24363 and 24384, and PR 24346).
    // Don't go back to the default, or '...', unless `npm run build` in src/client still passes with it.
    minimizer: [new TerserPlugin({ terserOptions: { compress: { passes: 2 } } })]
  }
};

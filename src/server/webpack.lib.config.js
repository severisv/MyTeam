const path = require('path');
const TerserPlugin = require('terser-webpack-plugin');

module.exports = {
    entry: [
        './client/scripts/lib.js'
    ],
    output: {
        filename: 'lib.bundle.js',
        path: path.resolve(__dirname, 'wwwroot/compiled/lib')
    },
    optimization: {
        // Terser, not webpack's built-in minifier: see src/client/webpack.prod.js.
        minimizer: [new TerserPlugin({ terserOptions: { compress: { passes: 2 } } })]
    }
};
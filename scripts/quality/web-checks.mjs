import { ESLint } from 'eslint';
import stylelint from 'stylelint';

export async function checkWeb(paths) {
  const eslint = new ESLint({ globInputPaths: false, warnIgnored: true });
  const scripts = paths.filter(file => /\.([cm]?ts|html)$/.test(file));
  const styles = paths.filter(file => /\.s?css$/.test(file));
  if (!scripts.length || !styles.length) throw new Error('No frontend sources found.');

  const results = await eslint.lintFiles(scripts);
  const css = await stylelint.lint({ files: styles, reportNeedlessDisables: true, reportInvalidScopeDisables: true });
  return { css, results, scripts, styles };
}

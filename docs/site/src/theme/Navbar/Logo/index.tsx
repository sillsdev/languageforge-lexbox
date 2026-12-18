import type {ReactNode} from 'react';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import useDocusaurusContext from '@docusaurus/useDocusaurusContext';
import type {ThemeConfig} from '@docusaurus/preset-classic';
import ThemedImage from '@theme/ThemedImage';

// The stock navbar logo takes one image; the site covers both products, so the brand shows both logos.
export default function NavbarLogo(): ReactNode {
  const {title, logo} = (useDocusaurusContext().siteConfig.themeConfig as ThemeConfig).navbar!;
  const fwLite = {light: useBaseUrl(logo!.src), dark: useBaseUrl(logo!.srcDark ?? logo!.src)};
  const lexbox = useBaseUrl('/img/lexbox-logo.svg');
  return (
    <Link to="/" className="navbar__brand">
      <div className="navbar__logo">
        <ThemedImage sources={fwLite} alt="" />
      </div>
      <div className="navbar__logo">
        <img src={lexbox} alt="" />
      </div>
      <b className="navbar__title text--truncate">{title}</b>
    </Link>
  );
}

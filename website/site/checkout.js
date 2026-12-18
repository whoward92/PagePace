const button = document.getElementById('buy-button');
const error = document.getElementById('buy-error');

button.addEventListener('click', async () => {
  button.disabled = true;
  button.textContent = 'Opening checkout…';
  error.hidden = true;
  try {
    const res = await fetch('/api/create-checkout', { method: 'POST' });
    const { url } = await res.json();
    // Only ever leave for Stripe.
    if (!res.ok || !url?.startsWith('https://checkout.stripe.com/')) throw new Error(`status ${res.status}`);
    window.location.href = url;
  } catch (err) {
    console.error('checkout:', err);
    error.textContent = 'Checkout could not open. Please try again in a minute.';
    error.hidden = false;
    button.disabled = false;
    button.textContent = 'Buy with card';
  }
});

// Stripe sends the buyer back with a session id: show the downloads without waiting for the email.
const params = new URLSearchParams(window.location.search);
const sessionId = params.get('session_id');
if (params.get('success') === 'true' && sessionId) showDownloads(sessionId);

async function showDownloads(id) {
  const box = document.getElementById('paid');
  box.hidden = false;
  box.textContent = 'Payment received. Fetching your downloads…';
  try {
    const res = await fetch(`/api/session-link?session_id=${encodeURIComponent(id)}`);
    if (!res.ok) throw new Error(`status ${res.status}`);
    const links = await res.json();

    const message = document.createElement('p');
    message.textContent = 'Thank you. Your downloads are ready, and the links are on their way to your email.';
    box.replaceChildren(message);
    for (const [platform, label] of [['android', 'Download for Android'], ['windows', 'Download for Windows']]) {
      const url = new URL(links[platform], window.location.origin);
      if (url.origin !== window.location.origin || url.pathname !== '/api/download') continue;
      const link = document.createElement('a');
      link.className = 'btn';
      link.href = url.href;
      link.textContent = label;
      box.append(link);
    }
    // Drop the session id from the address bar only once the links are on screen, so a reload can retry.
    window.history.replaceState({}, '', window.location.pathname);
  } catch (err) {
    console.error('downloads:', err);
    box.textContent = 'Payment received. Your download links will arrive by email. Reload this page to try again here.';
  }
}

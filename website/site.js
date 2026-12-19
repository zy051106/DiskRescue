const options = document.querySelector('.options');
const buttons = [...options.querySelectorAll('button')];
function select(view) {
  for (const button of buttons) {
    const active = button.dataset.view === view;
    button.setAttribute('aria-pressed', String(active));
    document.getElementById(button.dataset.view).hidden = !active;
  }
  document.querySelector('#guide').classList.toggle('rescue', view === 'rescue');
}
options.hidden = false;
buttons.forEach(button => button.onclick = () => select(button.dataset.view));
select('copy');

const zh = document.documentElement.lang === 'zh-CN';
const practice = document.querySelector('[data-ui]');
practice.hidden = false;
const feedback = practice.querySelector('[role=status]');
practice.querySelector('#safe').onclick = () => {
  feedback.textContent = zh ? '正确。取消提示后，再将可读文件救到另一块磁盘。' : 'Correct. Cancel first, then recover to a different disk.';
};
practice.querySelector('#unsafe').onclick = () => {
  feedback.textContent = zh ? '格式化可能覆盖数据。请重试。这里只是练习。' : 'Formatting may overwrite data. Try again. This is only practice.';
};
const pick = document.querySelector('#pick');
const input = document.querySelector('#zip');
const result = document.querySelector('#result');
if (window.crypto?.subtle) document.querySelector('#check').hidden = false;
pick.onclick = () => {
  result.textContent = '';
  input.value = '';
  input.click();
};
input.onchange = async () => {
  const file = input.files[0];
  if (!file) return;
  pick.disabled = true;
  try {
    if (file.size !== 7123754) throw Error();
    const bytes = await crypto.subtle.digest('SHA-256', await file.arrayBuffer());
    const hex = Array.from(new Uint8Array(bytes), b => b.toString(16).padStart(2,'0')).join('');
    if (hex !== document.querySelector('code').textContent.trim()) throw Error();
    result.textContent = zh ? '校验一致：v1.4.0-beta。' : 'Match: v1.4.0-beta.';
  } catch {
    result.textContent = zh ? '无法确认此版本，请勿解压或运行。' : 'Not verified. Do not extract or run this file.';
  } finally { pick.disabled = false; }
};
if ('IntersectionObserver' in window && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
  const observer = new IntersectionObserver(entries => {
    for (const e of entries) if(e.isIntersecting){
      e.target.classList.add('arrive');
      observer.unobserve(e.target);
    }
  });
  document.querySelectorAll('h2,article,#download>div,details,footer').forEach(node => observer.observe(node));
}

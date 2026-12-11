/** @type {import('tailwindcss').Config} */
module.exports = {
  content: [
    './Components/**/*.razor',
    './Pages/**/*.cshtml',
    './wwwroot/**/*.html'
  ],
  theme: {
    extend: {
      colors: {
        forest: { 50: '#eff8f1', 100: '#d9f0de', 500: '#25834a', 600: '#1d6c3c', 700: '#185632', 800: '#14482d', 900: '#103b25' },
        ink: '#17251d'
      },
      boxShadow: { panel: '0 18px 60px -28px rgba(15, 53, 31, .28)' }
    }
  },
  plugins: []
};

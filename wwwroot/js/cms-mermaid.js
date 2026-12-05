mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });
mermaid.run({ querySelector: '.cms-content pre[class~="mermaid" i]' })
    .catch(error => console.error('Failed to render Mermaid diagrams:', error));
